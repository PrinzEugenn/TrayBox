using System;
using System.Runtime.InteropServices;
using System.Text;

// Query identity without opening or reading another process's modules.
internal static class ProcessAccess
{
    [DllImport("kernel32.dll",SetLastError=true)] private static extern IntPtr OpenProcess(uint access,bool inherit,uint pid);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] private static extern bool QueryFullProcessImageNameW(IntPtr process,uint flags,StringBuilder name,ref uint size);
    [DllImport("kernel32.dll")] private static extern bool GetProcessTimes(IntPtr process,out long created,out long exited,out long kernel,out long user);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("advapi32.dll",SetLastError=true)] private static extern bool OpenProcessToken(IntPtr process,uint access,out IntPtr token);
    [DllImport("advapi32.dll",SetLastError=true)] private static extern bool GetTokenInformation(IntPtr token,int cls,IntPtr buffer,int length,out int needed);
    [DllImport("advapi32.dll")] private static extern IntPtr GetSidSubAuthorityCount(IntPtr sid);
    [DllImport("advapi32.dll")] private static extern IntPtr GetSidSubAuthority(IntPtr sid,uint index);
    internal static bool TryRead(uint pid,out string path,out long created,out int integrity,out int error)
    {
        path=null; created=0; integrity=-1; error=0;
        IntPtr process=OpenProcess(0x1000,false,pid);
        if(process==IntPtr.Zero) { error=Marshal.GetLastWin32Error(); return false; }
        try {
            var name=new StringBuilder(32768); uint length=(uint)name.Capacity;
            if(!QueryFullProcessImageNameW(process,0,name,ref length)) { error=Marshal.GetLastWin32Error(); return false; }
            long exited,kernel,user;
            if(!GetProcessTimes(process,out created,out exited,out kernel,out user)) return false;
            path=name.ToString();
            IntPtr token;
            if(OpenProcessToken(process,8,out token)) try {
                int needed; GetTokenInformation(token,25,IntPtr.Zero,0,out needed);
                if(needed>0 && needed<65536) {
                    IntPtr buffer=Marshal.AllocHGlobal(needed);
                    try { if(GetTokenInformation(token,25,buffer,needed,out needed)) {
                        IntPtr sid=Marshal.ReadIntPtr(buffer); byte count=Marshal.ReadByte(GetSidSubAuthorityCount(sid));
                        if(count>0) integrity=Marshal.ReadInt32(GetSidSubAuthority(sid,(uint)(count-1)));
                    } } finally { Marshal.FreeHGlobal(buffer); }
                }
            } finally { CloseHandle(token); }
            return true;
        } finally { CloseHandle(process); }
    }
    internal static string PathFor(uint pid)
    {
        string path; long created; int level,error;
        return TryRead(pid,out path,out created,out level,out error) ? path : null;
    }

    private static readonly System.Text.RegularExpressions.Regex MsixPackageVersionRegex =
        new System.Text.RegularExpressions.Regex(@"^([^_]+)_\d+(?:\.\d+){1,3}_([^_]+_[^_]*_[a-z0-9]+)$", System.Text.RegularExpressions.RegexOptions.Compiled);
    private static readonly System.Text.RegularExpressions.Regex AppVersionDirRegex =
        new System.Text.RegularExpressions.Regex(@"^app-\d+(?:\.\d+){1,3}(?:-[a-z0-9.]+)?$", System.Text.RegularExpressions.RegexOptions.Compiled);
    private static readonly System.Text.RegularExpressions.Regex NumericVersionDirRegex =
        new System.Text.RegularExpressions.Regex(@"^\d+\.\d+\.\d+(?:\.\d+)?$", System.Text.RegularExpressions.RegexOptions.Compiled);

    internal static string NormalizeExecutablePath(string path)
    {
        if (String.IsNullOrEmpty(path)) return "";
        string lower = path.Replace('/', '\\').ToLowerInvariant();
        string[] parts = lower.Split('\\');
        if (parts.Length <= 1) return lower;
        bool changed = false;
        for (int i = 0; i < parts.Length - 1; i++)
        {
            string seg = parts[i];
            if (seg.Length == 0) continue;
            if (i > 0 && parts[i - 1] == "windowsapps")
            {
                string replaced = MsixPackageVersionRegex.Replace(seg, "$1_{ver}_$2");
                if (!String.Equals(replaced, seg, StringComparison.Ordinal)) { parts[i] = replaced; changed = true; }
                continue;
            }
            if (AppVersionDirRegex.IsMatch(seg))
            {
                parts[i] = "app-{ver}";
                changed = true;
            }
            else if (NumericVersionDirRegex.IsMatch(seg))
            {
                parts[i] = "{ver}";
                changed = true;
            }
        }
        return changed ? String.Join("\\", parts) : lower;
    }

    internal static string NormalizeSelectionKey(string selection)
    {
        if (String.IsNullOrEmpty(selection)) return selection;
        int slot = selection.IndexOf('~');
        string rawBase64 = slot < 0 ? selection : selection.Substring(0, slot);
        string suffix = slot < 0 ? "" : selection.Substring(slot);
        try
        {
            string decoded = Encoding.UTF8.GetString(Convert.FromBase64String(rawBase64));
            int split = decoded.LastIndexOf('|');
            if (split <= 0 || split == decoded.Length - 1) return selection;
            string path = decoded.Substring(0, split);
            string icon = decoded.Substring(split + 1);
            string normalizedPath = NormalizeExecutablePath(path);
            if (String.Equals(normalizedPath, path, StringComparison.Ordinal)) return selection;
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(normalizedPath + "|" + icon)) + suffix;
        }
        catch (FormatException) { return selection; }
    }
}
