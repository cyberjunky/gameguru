using System.Security.AccessControl;
using System.Security.Principal;

namespace GameGuru.Core.Updates;

/// <summary>
/// %ProgramData%\GameGuru: what the administrator process acts on (settings, what Restore puts back, the Setup it
/// starts), out of reach of programs without administrator rights. Any user can create folders in ProgramData, so the
/// folder may already have been made by someone else. Only use it if it is a real folder, owned by administrators, that
/// nobody else can write to.
/// </summary>
internal static class ProtectedFolder
{
    public static string AdministratorFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "GameGuru");

    /// <summary>The data folder of the signed-in user. Its owner can read it, but only administrators can change it.</summary>
    public static string UserFolder { get; } = Path.Combine(AdministratorFolder, CurrentUser().Value);

    private static readonly SecurityIdentifier Admins = new(WellKnownSidType.BuiltinAdministratorsSid, null);
    private static readonly SecurityIdentifier LocalSystem = new(WellKnownSidType.LocalSystemSid, null);

    internal static SecurityIdentifier CurrentUser()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.User!;
    }

    /// <summary>Creates or checks <see cref="UserFolder"/>. Needs administrator rights.</summary>
    /// <returns>True when it is new.</returns>
    public static bool ProtectUserFolder()
    {
        // Readable, or File Explorer offers to "fix" that by giving the user full control.
        Protect(AdministratorFolder, new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null));
        return Protect(UserFolder, CurrentUser());
    }

    /// <summary>
    /// Creates the folder, or checks that it is safe. <paramref name="reader"/> may read what is in it. A folder that is
    /// not safe is moved aside, not used: an administrator can do that, and nothing in it can be trusted.
    /// </summary>
    /// <returns>True when it is new.</returns>
    public static bool Protect(string path, SecurityIdentifier? reader = null)
    {
        var info = new DirectoryInfo(path);
        if (info.Exists && !IsProtected(info))
        {
            Directory.Move(path, $"{path}.unsafe-{Guid.NewGuid():N}");
            info.Refresh();
        }
        bool isNew = !info.Exists;
        if (isNew)
        {
            const InheritanceFlags All = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
            var security = new DirectorySecurity();
            security.SetOwner(Admins);
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            foreach (var sid in new[] { Admins, LocalSystem })
                security.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl, All, PropagationFlags.None, AccessControlType.Allow));
            if (reader is not null)
                security.AddAccessRule(new FileSystemAccessRule(reader, FileSystemRights.ReadAndExecute, All, PropagationFlags.None, AccessControlType.Allow));
            info.Create(security);
            info.Refresh();
        }
        if (!IsProtected(info))
            throw new UnauthorizedAccessException($"The folder {path} was not made by GameGuru, or other users can change it. Remove or rename it and try again.");
        if (!isNew && reader is not null) AllowReading(info, reader);
        return isNew;
    }

    /// <summary>For a folder made by version 0.1.0, which only administrators could read.</summary>
    private static void AllowReading(DirectoryInfo folder, SecurityIdentifier reader)
    {
        var security = folder.GetAccessControl(AccessControlSections.Access);
        if (security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().Any(r => r.IdentityReference == reader)) return;
        security.AddAccessRule(new FileSystemAccessRule(reader, FileSystemRights.ReadAndExecute,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        folder.SetAccessControl(security);
    }

    internal static bool IsProtected(DirectoryInfo folder)
    {
        const FileSystemRights Read = FileSystemRights.ReadAndExecute | FileSystemRights.Synchronize;
        static bool Trusted(IdentityReference? id) =>
            id is SecurityIdentifier sid && (sid.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid) || sid.IsWellKnown(WellKnownSidType.LocalSystemSid));
        try
        {
            if (!folder.Exists || folder.Attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
            var security = folder.GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access);
            return Trusted(security.GetOwner(typeof(SecurityIdentifier))) && security.AreAccessRulesProtected
                && security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
                    .All(r => r.AccessControlType != AccessControlType.Allow || Trusted(r.IdentityReference) || (r.FileSystemRights & ~Read) == 0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
}
