using System.Text.Json;
using VirtualPacDrive.Tests.Support;

namespace VirtualPacDrive.Tests;

/// <summary>The installer ships NOTICE.txt: every package the program is built with must be credited in it.</summary>
public class NoticeTests
{
    private static string Notice => File.ReadAllText(Path.Combine(RepoPaths.Root, "NOTICE.txt"));

    [SkippableFact]
    public void Every_package_the_program_uses_is_named_in_the_notice()
    {
        string assets = Path.Combine(RepoPaths.Root, "src", "VirtualPacDrive.App", "obj", "project.assets.json");
        Skip.IfNot(File.Exists(assets), "the program has not been restored yet (dotnet build VirtualPacDrive.slnx)");

        using var json = JsonDocument.Parse(File.ReadAllText(assets));
        var packages = json.RootElement.GetProperty("libraries").EnumerateObject()
            .Where(l => l.Value.GetProperty("type").GetString() == "package")
            .Select(l => l.Name.Split('/')[0])
            .ToList();
        Assert.True(packages.Count > 10);

        string notice = Notice;
        var missing = packages.Where(id => !notice.Contains(id.Split('.')[0], StringComparison.OrdinalIgnoreCase)).ToList();
        Assert.True(missing.Count == 0, $"NOTICE.txt does not mention: {string.Join(", ", missing)}. Add them (and their licence) to NOTICE.txt.");
    }

    [Fact]
    public void The_notice_carries_the_licences_the_shim_refers_to()
    {
        string notice = Notice;
        Assert.Contains("Ben Baker", notice);
        Assert.Contains("Permission is hereby granted, free of charge", notice);
        Assert.Contains("Apache License", notice);
        Assert.Contains("Six Labors Split License", notice);
        Assert.Contains("not affiliated", notice);
        Assert.Contains("usbip-win2", notice);                          // the USB driver the installer carries
        Assert.Contains("BSD 2-Clause License", notice);

        string shim = File.ReadAllText(Path.Combine(RepoPaths.Root, "shim", "pacdrive_shim.c"));
        Assert.Contains("NOTICE.txt", shim);
    }
}
