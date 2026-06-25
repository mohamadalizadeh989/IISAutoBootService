using System.Diagnostics;
using Microsoft.Extensions.Options;
using Microsoft.Web.Administration;

namespace IISAutoBootService;

public sealed class Worker : BackgroundService
{
    private static readonly string[] SupportedProtocols = ["http", "https"];

    private readonly ILogger<Worker> _logger;
    private readonly IHostApplicationLifetime _lifetime;
    private readonly IISSettings _settings;

    public Worker(
        ILogger<Worker> logger,
        IHostApplicationLifetime lifetime,
        IOptions<IISSettings> settings)
    {
        _logger = logger;
        _lifetime = lifetime;
        _settings = settings.Value;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            _logger.LogInformation("IIS Auto Boot Service started at {time}", DateTimeOffset.Now);

            if (_settings.DelayBeforeStartSeconds > 0)
            {
                _logger.LogInformation("Waiting {seconds} seconds before starting.", _settings.DelayBeforeStartSeconds);
                await Task.Delay(TimeSpan.FromSeconds(_settings.DelayBeforeStartSeconds), stoppingToken);
            }

            await RestartIisAsync(stoppingToken);

            if (_settings.IisResetDelaySeconds > 0)
            {
                _logger.LogInformation("Waiting {seconds} seconds after IIS reset.", _settings.IisResetDelaySeconds);
                await Task.Delay(TimeSpan.FromSeconds(_settings.IisResetDelaySeconds), stoppingToken);
            }

            await EnsureIisStartedAsync(stoppingToken);

            var warmUpUrls = ResolveWarmUpUrls();

            using var httpClient = CreateHttpClient();

            foreach (var url in warmUpUrls)
            {
                await WarmUpUrlWithRetryAsync(httpClient, url, stoppingToken);
            }

            _logger.LogInformation("IIS Auto Boot Service task completed successfully. Service will remain running.");

            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("IIS Auto Boot Service is stopping because cancellation was requested.");
        }
        catch (Exception ex)
        {
            _logger.LogCritical(ex, "Fatal error in IIS Auto Boot Service. Service will stay alive to prevent restart loop.");

            try
            {
                await Task.Delay(Timeout.Infinite, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                _logger.LogInformation("IIS Auto Boot Service stopped after fatal error.");
            }
        }
    }



    private async Task RestartIisAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("Restarting IIS.");

        await RunCommandAsync(
            @"C:\Windows\System32\iisreset.exe",
            "/restart",
            cancellationToken);

        await RunCommandAsync(
            @"C:\Windows\System32\iisreset.exe",
            "/start",
            cancellationToken);
    }

    private async Task EnsureIisStartedAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("Ensuring IIS services are started.");

        await RunCommandAsync(
            @"C:\Windows\System32\net.exe",
            "start WAS",
            cancellationToken);

        await RunCommandAsync(
            @"C:\Windows\System32\net.exe",
            "start W3SVC",
            cancellationToken);

        await RunCommandAsync(
            @"C:\Windows\System32\inetsrv\appcmd.exe",
            "list site",
            cancellationToken);
    }

    private List<string> ResolveWarmUpUrls()
    {
        using var serverManager = new ServerManager();

        var site = serverManager.Sites
            .FirstOrDefault(x => string.Equals(x.Name, _settings.SiteName, StringComparison.OrdinalIgnoreCase));

        if (site is null)
        {
            throw new InvalidOperationException($"IIS site '{_settings.SiteName}' was not found.");
        }

        var baseUrls = site.Bindings
            .Where(binding => SupportedProtocols.Contains(binding.Protocol, StringComparer.OrdinalIgnoreCase))
            .Select(BuildBaseUrlFromBinding)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (baseUrls.Count == 0)
        {
            throw new InvalidOperationException(
                $"No http/https bindings were found for IIS site '{_settings.SiteName}'.");
        }

        var warmUpUrls = new List<string>();

        foreach (var baseUrl in baseUrls)
        {
            foreach (var appName in _settings.SubApplications.Where(x => !string.IsNullOrWhiteSpace(x)))
            {
                warmUpUrls.Add(BuildApplicationUrl(baseUrl, appName));
            }
        }

        _logger.LogInformation("Resolved warm-up URLs: {count}", warmUpUrls.Count);

        foreach (var url in warmUpUrls)
        {
            _logger.LogInformation("Warm-up target: {url}", url);
        }

        return warmUpUrls;
    }

    private static string BuildBaseUrlFromBinding(Binding binding)
    {
        var parts = binding.BindingInformation.Split(':');

        var port = parts.Length > 1 ? parts[1] : string.Empty;
        var host = parts.Length > 2 ? parts[2] : string.Empty;

        if (string.IsNullOrWhiteSpace(port))
        {
            throw new InvalidOperationException($"Invalid binding information: '{binding.BindingInformation}'.");
        }

        if (string.IsNullOrWhiteSpace(host) || host == "*" || host == "+")
        {
            host = "localhost";
        }

        var scheme = binding.Protocol.ToLowerInvariant();

        if (scheme is not ("http" or "https"))
        {
            throw new InvalidOperationException($"Unsupported protocol '{binding.Protocol}'.");
        }

        var defaultPort = scheme == "http" ? "80" : "443";
        var portSegment = port == defaultPort ? string.Empty : $":{port}";

        return $"{scheme}://{host}{portSegment}";
    }

    private static string BuildApplicationUrl(string baseUrl, string appName)
    {
        return $"{baseUrl.TrimEnd('/')}/{appName.TrimStart('/')}";
    }

    private static HttpClient CreateHttpClient()
    {
        return new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(60)
        };
    }

    private async Task WarmUpUrlWithRetryAsync(
        HttpClient httpClient,
        string url,
        CancellationToken cancellationToken)
    {
        const int maxAttempts = 6;
        var delayBetweenAttempts = TimeSpan.FromSeconds(15);

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                _logger.LogInformation(
                    "Warming up: {url}. Attempt {attempt}/{maxAttempts}",
                    url,
                    attempt,
                    maxAttempts);

                using var response = await httpClient.GetAsync(url, cancellationToken);

                _logger.LogInformation(
                    "Warm-up result for {url}: HTTP {statusCode}",
                    url,
                    (int)response.StatusCode);

                if ((int)response.StatusCode < 500)
                {
                    return;
                }

                _logger.LogWarning(
                    "Warm-up returned server error for {url}: HTTP {statusCode}",
                    url,
                    (int)response.StatusCode);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    ex,
                    "Warm-up failed for {url}. Attempt {attempt}/{maxAttempts}",
                    url,
                    attempt,
                    maxAttempts);
            }

            if (attempt < maxAttempts)
            {
                await Task.Delay(delayBetweenAttempts, cancellationToken);
            }
        }

        _logger.LogWarning("Warm-up did not complete successfully for {url}", url);
    }

    private async Task<int> RunCommandAsync(
        string fileName,
        string arguments,
        CancellationToken cancellationToken)
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using var process = new Process
            {
                StartInfo = startInfo,
                EnableRaisingEvents = true
            };

            _logger.LogInformation("Running command: {fileName} {arguments}", fileName, arguments);

            if (!process.Start())
            {
                _logger.LogError("Failed to start process: {fileName}", fileName);
                return -1;
            }

            var outputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);

            await process.WaitForExitAsync(cancellationToken);

            var output = await outputTask;
            var error = await errorTask;

            if (!string.IsNullOrWhiteSpace(output))
            {
                _logger.LogInformation("{fileName} output: {output}", fileName, output.Trim());
            }

            if (!string.IsNullOrWhiteSpace(error))
            {
                _logger.LogWarning("{fileName} error: {error}", fileName, error.Trim());
            }

            _logger.LogInformation(
                "Command finished: {fileName} {arguments}. ExitCode: {exitCode}",
                fileName,
                arguments,
                process.ExitCode);

            return process.ExitCode;
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning("Command cancelled: {fileName} {arguments}", fileName, arguments);
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Command failed: {fileName} {arguments}", fileName, arguments);
            return -1;
        }
    }
}
