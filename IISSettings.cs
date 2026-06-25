using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace IISAutoBootService;

public sealed class IISSettings
{
    public int DelayBeforeStartSeconds { get; set; } = 60;

    public string SiteName { get; set; } = string.Empty;

    public bool PerformIISReset { get; set; } = true;

    public int IisResetDelaySeconds { get; set; } = 20;

    public List<string> AppPools { get; set; } = new();

    public List<string> SubApplications { get; set; } = new();
}
