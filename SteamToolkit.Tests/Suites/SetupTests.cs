using System.IO;
using SteamToolkit.Setup;
using SteamToolkit.Tests.Framework;

namespace SteamToolkit.Tests.Suites;

/// <summary>
/// The installer and uninstaller must only ever touch their own files. Up to 2.6.0 a typed install path was used as-is and
/// uninstall ran <c>rmdir /s /q</c> on it, so installing into "D:\" (or a Steam library) and uninstalling wiped the folder.
/// </summary>
[TestFixture(Name = "Setup and uninstall")]
public sealed class SetupTests : IDisposable
{
    private readonly TempDirectory _temp = new("setup");

    public void Dispose() => _temp.Dispose();

    [Test]
    public void A_typed_folder_gets_the_product_folder_appended()
    {
        Assert.Equal(@"D:\Car's Steam Toolkit", SetupService.NormalizeInstallDir(@"D:\"));
        Assert.Equal(@"D:\Tools\Car's Steam Toolkit", SetupService.NormalizeInstallDir(@"D:\Tools"));
        Assert.Equal(@"D:\Tools\Car's Steam Toolkit", SetupService.NormalizeInstallDir(@"D:\Tools\"));
    }

    [Test]
    public void A_product_named_folder_is_used_as_it_is()
    {
        Assert.Equal(@"D:\Apps\Car's Steam Toolkit", SetupService.NormalizeInstallDir(@"D:\Apps\Car's Steam Toolkit"));
        Assert.Equal(@"D:\Apps\car's steam toolkit", SetupService.NormalizeInstallDir(@"D:\Apps\car's steam toolkit\"));
    }

    [Test]
    public void Uninstall_removes_only_the_installed_exe_and_keeps_anything_else()
    {
        var dir = _temp.CreateDir("library");
        _temp.WriteFile(@"library\" + SetupService.ExeName, "app");
        var precious = _temp.WriteFile(@"library\steamapps\common\Game\game.exe", "game");

        SetupService.RemoveProgramFiles(dir);

        Assert.False(File.Exists(Path.Combine(dir, SetupService.ExeName)));
        Assert.True(File.Exists(precious), "files the installer didn't put there must survive uninstall");
        Assert.True(Directory.Exists(dir));
    }

    [Test]
    public void Uninstall_removes_the_folder_when_only_the_exe_was_in_it()
    {
        var dir = _temp.CreateDir("Car's Steam Toolkit");
        _temp.WriteFile(@"Car's Steam Toolkit\" + SetupService.ExeName, "app");

        SetupService.RemoveProgramFiles(dir);

        Assert.False(Directory.Exists(dir));
    }
}
