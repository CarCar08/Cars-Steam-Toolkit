using System.IO;
using System.IO.Compression;
using SteamToolkit.Services;
using SteamToolkit.Shared.Diagnostics;
using SteamToolkit.Steam;
using SteamToolkit.Tests.Framework;

namespace SteamToolkit.Tests.Suites;

/// <summary>
/// Covers backups that guard an edit, restores, and retention.
///
/// <para>The headline case is the 2.6.0 bug: a safety backup closed Steam, then started it again
/// straight away, so the edit that followed (account switch, launch options, library removal)
/// either refused because Steam was running or, for a restore, closed it a second time
/// mid-start. Every edit now runs inside one close and one start.</para>
/// </summary>
[TestFixture(Name = "Configuration backups")]
public sealed class BackupServiceTests : IDisposable
{
    private readonly TempDirectory _temp = new("backups");

    public BackupServiceTests()
    {
        _temp.WriteFile(@"steam\config\config.vdf", "\"InstallConfigStore\"\n{\n}\n");
        _temp.WriteFile(@"steam\config\loginusers.vdf", "\"users\"\n{\n}\n");
        _temp.WriteFile(@"steam\config\libraryfolders.vdf", "\"libraryfolders\"\n{\n}\n");
        _temp.WriteFile(@"steam\userdata\123\config\localconfig.vdf", "\"UserLocalConfigStore\"\n{\n}\n");
    }

    public void Dispose() => _temp.Dispose();

    private string InstallDir => _temp.Combine("steam");

    private string BackupsDir => Path.Combine(_temp.Combine("data"), "Backups");

    private BackupService NewService(FakeSteamSession session) =>
        new(new FakeSteamPaths(InstallDir), session, AppPaths.ForDataDirectory(_temp.Combine("data")));

    [Test]
    public void Edit_runs_with_Steam_closed_and_Steam_starts_once_afterwards()
    {
        var session = new FakeSteamSession(running: true);
        var steamRunningDuringEdit = true;

        var result = NewService(session).RunWithSteamClosedAsync(
            BackupKind.PreAccountSwitch,
            BackupScope.ConfigOnly,
            "test",
            _ =>
            {
                steamRunningDuringEdit = session.IsRunning;
                return Task.FromResult(OpResult.Success("edited"));
            },
            "-silent").GetAwaiter().GetResult();

        Assert.True(result.Ok, result.Message);
        Assert.False(steamRunningDuringEdit, "the edit must see Steam closed");
        Assert.Equal(1, session.Stops);
        Assert.Equal(1, session.Starts);
        Assert.Equal("-silent", session.LastStartArguments);
        Assert.Count(1, Directory.GetFiles(BackupsDir, "*PreAccountSwitch*.zip"));
    }

    [Test]
    public void Steam_that_was_not_running_is_not_started()
    {
        var session = new FakeSteamSession(running: false);

        var result = NewService(session).RunWithSteamClosedAsync(
            BackupKind.PreLaunchOptions, BackupScope.ConfigPlusUserConfig, "test",
            _ => Task.FromResult(OpResult.Success("edited"))).GetAwaiter().GetResult();

        Assert.True(result.Ok, result.Message);
        Assert.Equal(0, session.Stops);
        Assert.Equal(0, session.Starts);
    }

    [Test]
    public void A_failed_backup_skips_the_edit_but_still_starts_Steam_again()
    {
        foreach (var file in Directory.GetFiles(InstallDir, "*.vdf", SearchOption.AllDirectories)) File.Delete(file);

        var session = new FakeSteamSession(running: true);
        var editRan = false;

        var result = NewService(session).RunWithSteamClosedAsync(
            BackupKind.PreAccountSwitch, BackupScope.ConfigOnly, "test",
            _ =>
            {
                editRan = true;
                return Task.FromResult(OpResult.Success("edited"));
            }).GetAwaiter().GetResult();

        Assert.False(result.Ok);
        Assert.False(editRan, "nothing may change without a backup");
        Assert.Contains(result.Message, "nothing was changed");
        Assert.Equal(1, session.Starts);
    }

    [Test]
    public void An_edit_that_throws_still_starts_Steam_again()
    {
        var session = new FakeSteamSession(running: true);
        var service = NewService(session);

        Assert.Throws<InvalidOperationException>(() => service.RunWithSteamClosedAsync(
            BackupKind.PreRiskyAction, BackupScope.ConfigOnly, "test",
            _ => throw new InvalidOperationException("boom")).GetAwaiter().GetResult());

        Assert.Equal(1, session.Starts);
    }

    [Test]
    public void Restore_closes_Steam_once_and_starts_it_once()
    {
        var service = NewService(new FakeSteamSession(running: false));
        var backup = service.CreateAsync(BackupKind.Manual, BackupScope.ConfigOnly, "test").GetAwaiter().GetResult();
        Assert.True(backup.Ok, backup.Message);

        File.WriteAllText(Path.Combine(InstallDir, "config", "config.vdf"), "changed since the backup");

        var session = new FakeSteamSession(running: true);
        var result = NewService(session).RestoreAsync(backup.Value!, "test").GetAwaiter().GetResult();

        Assert.True(result.Ok, result.Message);
        Assert.Equal(1, session.Stops);
        Assert.Equal(1, session.Starts);
        Assert.Equal("\"InstallConfigStore\"\n{\n}\n", File.ReadAllText(Path.Combine(InstallDir, "config", "config.vdf")));
    }

    [Test]
    public void Restore_writes_only_files_the_manifest_lists()
    {
        var service = NewService(new FakeSteamSession(running: false));
        var backup = service.CreateAsync(BackupKind.Manual, BackupScope.ConfigOnly, "test").GetAwaiter().GetResult();
        Assert.True(backup.Ok, backup.Message);

        // Something added to the zip after it was made: verification can't see it, and it must
        // never reach the Steam folder.
        using (var archive = ZipFile.Open(backup.Value!.Path, ZipArchiveMode.Update))
        {
            using var writer = new StreamWriter(archive.CreateEntry("steam.exe").Open());
            writer.Write("not Steam");
        }

        var result = service.RestoreAsync(backup.Value!, "test").GetAwaiter().GetResult();

        Assert.True(result.Ok, result.Message);
        Assert.False(File.Exists(Path.Combine(InstallDir, "steam.exe")));
        Assert.Contains(result.Message, "Ignored 1 file(s)");
    }

    [Test]
    public void Restore_safety_backup_covers_the_same_files_as_the_backup_being_restored()
    {
        var service = NewService(new FakeSteamSession(running: false));
        var backup = service.CreateAsync(BackupKind.PreLaunchOptions, BackupScope.ConfigPlusUserConfig, "test").GetAwaiter().GetResult();
        Assert.True(backup.Ok, backup.Message);

        var result = service.RestoreAsync(backup.Value!, "test").GetAwaiter().GetResult();
        Assert.True(result.Ok, result.Message);

        var safety = Directory.GetFiles(BackupsDir, "*PreRestore*.zip").Single();
        using var archive = ZipFile.OpenRead(safety);
        Assert.NotNull(archive.GetEntry("userdata/123/config/localconfig.vdf"),
            "restoring a backup with per-user configs must first save the current per-user configs");
    }

    [Test]
    public void Two_backups_in_the_same_second_both_survive()
    {
        var service = NewService(new FakeSteamSession(running: false));

        var first = service.CreateAsync(BackupKind.Manual, BackupScope.ConfigOnly, "test").GetAwaiter().GetResult();
        var second = service.CreateAsync(BackupKind.Manual, BackupScope.ConfigOnly, "test").GetAwaiter().GetResult();

        Assert.True(first.Ok, first.Message);
        Assert.True(second.Ok, second.Message);
        Assert.True(File.Exists(first.Value!.Path), "the second backup must not delete the first");
        Assert.True(File.Exists(second.Value!.Path));
        Assert.NotEqual(first.Value!.Path, second.Value!.Path);
    }

    [Test]
    public void Manual_backups_cannot_push_out_pre_risky_action_backups()
    {
        Directory.CreateDirectory(BackupsDir);
        var stamp = DateTime.UtcNow.AddDays(-30);

        for (var i = 0; i < 11; i++)
        {
            Seed($"SteamConfig_20260101_{i:000000}_Manual.zip", stamp.AddMinutes(i));
            Seed($"SteamConfig_20260101_{i:000000}_PreRiskyAction.zip", stamp.AddMinutes(i));
        }

        Seed("SteamConfig_20250101_000000_PreRestore.zip", stamp.AddYears(-1));

        var created = NewService(new FakeSteamSession(running: false))
            .CreateAsync(BackupKind.Manual, BackupScope.ConfigOnly, "test").GetAwaiter().GetResult();
        Assert.True(created.Ok, created.Message);

        Assert.Count(10, Directory.GetFiles(BackupsDir, "*_Manual*.zip"));
        Assert.Count(10, Directory.GetFiles(BackupsDir, "*_PreRiskyAction*.zip"));
        Assert.Count(1, Directory.GetFiles(BackupsDir, "*_PreRestore*.zip"));
        Assert.True(File.Exists(created.Value!.Path), "the newest backup is never the one pruned");
    }

    private void Seed(string fileName, DateTime lastWriteUtc)
    {
        var path = Path.Combine(BackupsDir, fileName);
        File.WriteAllText(path, "placeholder");
        File.SetLastWriteTimeUtc(path, lastWriteUtc);
    }
}
