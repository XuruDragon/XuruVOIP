using System;
using System.Collections.Generic;
using System.IO;
using Xunit;
using XuruVoipClient.Services;

namespace XuruVoipClient.Tests;

public class ScreenshotPathsTests
{
    private const string Pictures = @"C:\Users\pilot\Pictures";
    private const string LocalAppData = @"C:\Users\pilot\AppData\Local";

    private static Func<Environment.SpecialFolder, string> Folders(string pictures, string localAppData) => folder => folder switch
    {
        Environment.SpecialFolder.MyPictures => pictures,
        Environment.SpecialFolder.LocalApplicationData => localAppData,
        _ => ""
    };

    [Fact]
    public void ResolveDirectory_ShouldUsePicturesSubfolder()
    {
        string dir = ScreenshotPaths.ResolveDirectory(Folders(Pictures, LocalAppData));

        Assert.Equal(Path.Combine(Pictures, "XuruVOIP"), dir);
    }

    [Fact]
    public void ResolveDirectory_ShouldFallBackToLocalAppData_WhenPicturesIsUnavailable()
    {
        string dir = ScreenshotPaths.ResolveDirectory(Folders("", LocalAppData));

        Assert.Equal(Path.Combine(LocalAppData, "XuruVoip", "Screenshots"), dir);
    }

    [Fact]
    public void ResolveDirectory_ShouldNeverUseTheInstallDirectory()
    {
        string dir = ScreenshotPaths.ResolveDirectory(Environment.GetFolderPath);

        Assert.False(dir.StartsWith(AppContext.BaseDirectory, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void EnsureDirectory_ShouldCreatePicturesSubfolder()
    {
        var created = new List<string>();

        string dir = ScreenshotPaths.EnsureDirectory(Folders(Pictures, LocalAppData), created.Add);

        Assert.Equal(Path.Combine(Pictures, "XuruVOIP"), dir);
        Assert.Equal(new[] { dir }, created);
    }

    [Fact]
    public void EnsureDirectory_ShouldFallBackToLocalAppData_WhenPicturesIsNotWritable()
    {
        var created = new List<string>();
        string picturesDir = Path.Combine(Pictures, "XuruVOIP");

        string dir = ScreenshotPaths.EnsureDirectory(Folders(Pictures, LocalAppData), path =>
        {
            if (path == picturesDir) throw new UnauthorizedAccessException("denied");
            created.Add(path);
        });

        Assert.Equal(Path.Combine(LocalAppData, "XuruVoip", "Screenshots"), dir);
        Assert.Equal(new[] { dir }, created);
    }

    [Fact]
    public void EnsureDirectory_ShouldCreateTheFolderOnDisk()
    {
        string root = Path.Combine(Path.GetTempPath(), "xuruvoip-shots-" + Guid.NewGuid().ToString("N"));
        try
        {
            string dir = ScreenshotPaths.EnsureDirectory(Folders(root, ""), path => Directory.CreateDirectory(path));

            Assert.True(Directory.Exists(dir));
            Assert.Equal(Path.Combine(root, "XuruVOIP"), dir);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Fact]
    public void BuildFileName_ShouldUseTheScreenshotPattern()
    {
        Assert.Equal("sc_screenshot_20261201_143005.png", ScreenshotPaths.BuildFileName(new DateTime(2026, 12, 1, 14, 30, 5)));
    }
}
