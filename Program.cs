using IISAutoBootService;
using Microsoft.Extensions.Hosting;

var builder = Host.CreateDefaultBuilder(args)
    .UseWindowsService(options =>
    {
        options.ServiceName = "IIS Auto Boot Service";
    })
    .ConfigureServices((context, services) =>
    {
        services.Configure<IISSettings>(context.Configuration.GetSection("IISSettings"));
        services.AddHostedService<Worker>();
    });

var host = builder.Build();
host.Run();
