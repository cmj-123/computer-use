using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;

namespace ComputerUse
{
    // Resolve only explicit names in the user's request. Never execute a link
    // verb, its arguments, or any text supplied by a model or a screenshot.
    internal static class InstalledApps
    {
        static IEnumerable<string> Links(string root,CancellationToken token)
        {
            if(String.IsNullOrEmpty(root) || !Directory.Exists(root)) yield break;
            var pending=new Stack<string>();
            pending.Push(root);
            while(pending.Count!=0)
            {
                token.ThrowIfCancellationRequested();
                string dir=pending.Pop();
                string[] files;
                try
                {
                    if((File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0) continue;
                    files=Directory.GetFiles(dir,"*.lnk");
                    foreach(string child in Directory.GetDirectories(dir)) pending.Push(child);
                }
                catch(UnauthorizedAccessException) { continue; }
                catch(IOException) { continue; }
                foreach(string file in files) yield return file;
            }
        }

        internal static bool Allowed(string path,string args)
        {
            return String.IsNullOrWhiteSpace(args) && Regex.IsMatch(path??"", @"^[a-zA-Z]:\\") &&
                String.Equals(Path.GetExtension(path),".exe",StringComparison.OrdinalIgnoreCase) &&
                !Regex.IsMatch(Path.GetFileNameWithoutExtension(path),@"unins|uninstall|setup|installer|^(cmd|powershell|pwsh|mshta|wscript|cscript|rundll32|regsvr32|shutdown|msiexec|wt|reg|computeruse)$",RegexOptions.IgnoreCase);
        }

        static IEnumerable<string> DesktopLinks(string folder)
        {
            if(!String.IsNullOrEmpty(folder) && Directory.Exists(folder)) return Directory.GetFiles(folder,"*.lnk");
            return new string[0];
        }

        internal static string Registered(string name)
        {
            if(!Regex.IsMatch(name,@"^[\p{L}\p{N} _+-]{1,50}$")) return null;
            foreach(var hive in new[]{Microsoft.Win32.Registry.CurrentUser,Microsoft.Win32.Registry.LocalMachine})
            using(var key=hive.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths\"+name+".exe"))
            {
                if(key==null) continue;
                string path=(key.GetValue(null) as string??"").Trim('"');
                if(Allowed(path,"") && String.Equals(Path.GetFileNameWithoutExtension(path),name,StringComparison.OrdinalIgnoreCase)
                    && new DriveInfo(Path.GetPathRoot(path)).DriveType==DriveType.Fixed && File.Exists(path)) return path;
            }
            return null;
        }

        internal static string Find(string name,CancellationToken token,bool desktop=false)
        {
            string[] names=name=="微信"?new[]{"微信","WeChat","Weixin"}:new[]{name};
            var matches=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var folder in desktop ? new[]{Environment.SpecialFolder.DesktopDirectory,Environment.SpecialFolder.CommonDesktopDirectory} :
                new[]{Environment.SpecialFolder.Programs,Environment.SpecialFolder.CommonPrograms})
            foreach(var file in desktop ? DesktopLinks(Environment.GetFolderPath(folder)) : Links(Environment.GetFolderPath(folder),token))
            {
                if(!names.Contains(Path.GetFileNameWithoutExtension(file),StringComparer.OrdinalIgnoreCase)) continue;
                token.ThrowIfCancellationRequested();
                dynamic shell=null,link=null;
                try
                {
                    shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true));
                    link=shell.CreateShortcut(file);
                    string path=link.TargetPath;
                    if(!Allowed(path,(string)link.Arguments)) continue;
                    if(name=="微信" && !Regex.IsMatch(Path.GetFileName(path),@"^(WeChat|Weixin)\.exe$",RegexOptions.IgnoreCase)) continue;
                    if(new DriveInfo(Path.GetPathRoot(path)).DriveType==DriveType.Fixed && File.Exists(path))
                        matches.Add(Path.GetFullPath(path));
                }
                catch(COMException) {}
                catch(IOException) {}
                finally
                {
                    if(link!=null) Marshal.ReleaseComObject(link);
                    if(shell!=null) Marshal.ReleaseComObject(shell);
                }
            }
            if(matches.Count>1) throw new UserError("有多个同名应用，请先手动打开 "+name);
            return matches.SingleOrDefault();
        }
    }
}