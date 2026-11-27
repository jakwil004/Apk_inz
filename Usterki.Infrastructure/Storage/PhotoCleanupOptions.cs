using System;
using System.Collections.Generic;
using System.Text;
using System.ComponentModel.DataAnnotations;

namespace Usterki.Infrastructure.Storage;

public sealed class PhotoCleanupOptions
{
    public const string SectionName = "PhotoCleanup";

    public bool Enabled { get; set; }

    public bool DryRun { get; set; } = true;

    [Range(1, 8760)]
    public int MinimumAgeHours { get; set; } = 24;

    [Range(1, 1440)]
    public int IntervalMinutes { get; set; } = 15;

    [Range(1, 500)]
    public int BatchSize { get; set; } = 100;
}