using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using GameGuru.Core.Updates;

namespace GameGuru.Core.Tests;

/// <summary>GameGuru acts on these files with administrator rights, so what they may make it do is limited.</summary>
[TestClass]
public class DataFolderTests
{
    private string _folder = "";

    [TestInitialize]
    public void Create() => _folder = Directory.CreateTempSubdirectory("gameguru-test-").FullName;

    [TestCleanup]
    public void Delete() => Directory.Delete(_folder, true);

    [TestMethod]
    public void OnlyKnownListEntriesAreTakenOver()
    {
        var old = new Settings { ListsVersion = Settings.CurrentListsVersion, PingTarget = "9.9.9.9", AutoGamingMode = false, EnabledSteps = ["apps", "defender"], KnownSteps = ["apps", "defender"] };
        old.AppsToClose.Remove("Teams");
        old.AppsToClose.Add("SecurityApp");
        old.ServicesToStop.Add("WinDefend");
        old.ServicePrefixesToStop.Add("");
        old.DefenderExclusions = [@"C:\Users"];

        var (s, leftOut) = Settings.Import(JsonSerializer.Serialize(old));

        Assert.AreEqual("9.9.9.9", s.PingTarget);
        Assert.IsFalse(s.AutoGamingMode);
        Assert.DoesNotContain("Teams", s.AppsToClose);
        Assert.Contains("chrome", s.AppsToClose);
        Assert.IsEmpty(s.DefenderExclusions);
        CollectionAssert.AreEqual(new[] { "apps" }, s.EnabledSteps);
        CollectionAssert.AreEqual(new[] { "SecurityApp", "WinDefend", "", @"C:\Users", "the Defender step" }, leftOut);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("not json")]
    [DataRow("null")]
    [DataRow("""{ "AppsToClose": null, "ServicesToStop": null, "ServicePrefixesToStop": null, "DefenderExclusions": null, "GameExe": null, "EarlyTriggers": null }""")]
    public void DamagedSettingsAreNotAProblem(string json)
    {
        var (s, leftOut) = Settings.Import(json);
        Assert.AreEqual("bf6.exe", s.GameExe);
        Assert.IsNotNull(s.EarlyTriggers);
        Assert.IsEmpty(leftOut);
    }

    [TestMethod]
    public void RestoreOnlyDoesWhatGamingModeCanHaveChanged()
    {
        var s = OptState.Parse("""
            { "Active": true, "PreviousPowerScheme": "381b4222-f694-41f0-9685-ff5bb260df2e /x", "GraphicsPerfStartType": "demand binPath= C:\\evil.exe",
              "Registry": { "HKLM\\SOFTWARE\\Policies\\Evil|On": 1, "HKCU\\System\\GameConfigStore|GameDVR_Enabled": 1 },
              "SetValues": { "HKLM\\SOFTWARE\\Policies\\Evil|On": 1 } }
            """);
        Assert.IsTrue(s.Active);
        Assert.IsNull(s.PreviousPowerScheme);
        Assert.IsNull(s.GraphicsPerfStartType);
        CollectionAssert.AreEqual(new[] { @"HKCU\System\GameConfigStore|GameDVR_Enabled" }, s.Registry.Keys);
        Assert.IsEmpty(s.SetValues);
    }

    [TestMethod]
    public void WhatGamingModeRecordedIsKept()
    {
        const string Json = """
            { "Active": true, "PreviousPowerScheme": "381b4222-f694-41f0-9685-ff5bb260df2e", "GraphicsPerfStartType": "demand", "StoppedServices": ["WSearch"],
              "Registry": { "HKLM\\SOFTWARE\\Microsoft\\Windows\\Dwm|OverlayTestMode": null, "HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\GameDVR|AppCaptureEnabled": 1 } }
            """;
        var s = OptState.Parse(Json);
        Assert.IsNotNull(s.PreviousPowerScheme);
        Assert.AreEqual("demand", s.GraphicsPerfStartType);
        Assert.HasCount(1, s.StoppedServices);
        Assert.HasCount(2, s.Registry);
    }

    [TestMethod]
    public void TheOldFolderIsTakenOverOnce()
    {
        string from = Path.Combine(_folder, "old"), to = Path.Combine(_folder, "new");
        new Settings { PingTarget = "9.9.9.9" }.SaveTo(from);
        new OptState { Active = true, StoppedServices = ["Spooler", "EventLog"] }.SaveTo(from);
        new UpdateState { LastVersion = "0.1.0" }.Save(from);
        var notes = new List<string>();

        DataFolder.Import(from, to, notes);

        Assert.Contains("9.9.9.9", File.ReadAllText(Path.Combine(to, "settings.json")));
        var state = OptState.Parse(File.ReadAllText(Path.Combine(to, OptState.FileName)));
        Assert.IsTrue(state.Active);
        Assert.DoesNotContain("EventLog", state.StoppedServices);
        Assert.AreEqual("0.1.0", UpdateState.Load(to).LastVersion);
        Assert.HasCount(1, notes);
    }

    [TestMethod]
    [DataRow("it's")]
    [DataRow("a\u2019; Write-Output HACKED; \u2019b")]   // PowerShell reads curly quotes as quotes too
    [DataRow("$(Write-Output HACKED) \"x\"")]
    public void ValuesAreNeverRunAsPowerShell(string value)
    {
        Assert.AreEqual(0, WindowsTools.PowerShell("[Console]::Out.Write($env:GAMEGURU_TEST)", out string output, ("GAMEGURU_TEST", value)));
        Assert.AreEqual(value, output);
    }

    [TestMethod]
    public void AFailedPowerShellCommandIsNoticed() =>
        Assert.AreNotEqual(0, WindowsTools.PowerShell("$ErrorActionPreference = 'Stop'; Get-Item C:\\does-not-exist", out _));

    [TestMethod]
    public void AnOrdinaryFolderIsNotProtected() => Assert.IsFalse(ProtectedFolder.IsProtected(new DirectoryInfo(_folder)));

    [TestMethod]
    public void AdministratorsGetAFolderThatTheUserCanOnlyRead()
    {
        if (!DataFolder.IsAdmin) Assert.Inconclusive("Needs administrator rights; the build on GitHub has them.");
        string path = Path.Combine(_folder, "data");
        var user = ProtectedFolder.CurrentUser();

        // Someone else made it first: it is moved aside.
        Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(path, "settings.json"), "planted");
        Assert.IsTrue(ProtectedFolder.Protect(path, user));
        Assert.IsEmpty(Directory.GetFileSystemEntries(path));

        string file = Path.Combine(path, "sub", "file.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "x");
        Assert.IsFalse(ProtectedFolder.Protect(path, user));
        Assert.IsTrue(File.Exists(file));

        var security = new FileInfo(file).GetAccessControl();
        Assert.IsTrue(((SecurityIdentifier)security.GetOwner(typeof(SecurityIdentifier))!).IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid));
        var rule = security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().Single(r => r.IdentityReference == user);
        Assert.AreEqual(FileSystemRights.ReadAndExecute | FileSystemRights.Synchronize, rule.FileSystemRights);

        // The user got full control, for example through File Explorer: not safe any more.
        var folder = new DirectoryInfo(path);
        var changed = folder.GetAccessControl();
        changed.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.FullControl, AccessControlType.Allow));
        folder.SetAccessControl(changed);
        Assert.IsFalse(ProtectedFolder.IsProtected(new DirectoryInfo(path)));
        Assert.IsTrue(ProtectedFolder.Protect(path, user));

        // A folder that version 0.1.0 made becomes readable.
        string first = Path.Combine(_folder, "first");
        Assert.IsTrue(ProtectedFolder.Protect(first));
        Assert.IsFalse(ProtectedFolder.Protect(first, user));
        Assert.IsTrue(new DirectoryInfo(first).GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().Any(r => r.IdentityReference == user));
        Assert.IsTrue(ProtectedFolder.IsProtected(new DirectoryInfo(first)));
    }
}
