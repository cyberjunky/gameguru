using System.Security.AccessControl;
using System.Security.Principal;

namespace GameGuru.Core.Updates;

/// <summary>
/// %ProgramData%\GameGuru: where the administrator process keeps the Setup it starts. Any user can create folders in
/// ProgramData, so the folder may already have been made by someone else. Only use it if it is a real folder, owned by
/// administrators, that nobody else can write to.
/// </summary>
internal static class ProtectedFolder
{
    public static string AdministratorFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "GameGuru");

    public static void Protect(string path)
    {
        var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var info = new DirectoryInfo(path);
        if (!info.Exists)
        {
            var security = new DirectorySecurity();
            security.SetOwner(admins);
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            foreach (var sid in new[] { admins, system })
                security.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            info.Create(security);
            info.Refresh();
        }
        if (!IsProtected(info))
            throw new UnauthorizedAccessException($"The folder {path} was not made by GameGuru, or other users can change it. Remove or rename it and try again.");
    }

    private static bool IsProtected(DirectoryInfo folder)
    {
        static bool Trusted(IdentityReference? id) =>
            id is SecurityIdentifier sid && (sid.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid) || sid.IsWellKnown(WellKnownSidType.LocalSystemSid));
        try
        {
            if (!folder.Exists || folder.Attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
            var security = folder.GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access);
            return Trusted(security.GetOwner(typeof(SecurityIdentifier))) && security.AreAccessRulesProtected
                && security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
                    .All(r => r.AccessControlType != AccessControlType.Allow || Trusted(r.IdentityReference));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
}
