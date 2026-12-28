using System.Runtime.InteropServices;

// Windows' and the graphics driver's own libraries only: never one from a folder on the user's PATH.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
