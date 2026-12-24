using System;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;

namespace ComputerUse
{
    internal static class PackagedApps
    {
        [ComImport,Guid("2e941141-7f97-4756-ba1d-9decde894a3d"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ActivationManager
        {
            [PreserveSig] int ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string appId,
                [MarshalAs(UnmanagedType.LPWStr)] string arguments,uint flags,out uint pid);
        }

        static readonly object sync = new object();
        static Task<Dictionary<string,string>> index;
        static DateTime expires;

        internal static Task<Dictionary<string,string>> Prepare()
        {
            lock(sync)
            {
                if(index==null || index.IsFaulted || (index.IsCompleted && DateTime.UtcNow>=expires))
                {
                    expires=DateTime.UtcNow.AddSeconds(90);
                    index=Task.Run((Func<Dictionary<string,string>>)ReadIndex);
                }
                return index;
            }
        }

        static Dictionary<string,string> ReadIndex()
        {
            dynamic shell=null,folder=null,items=null;
            var entries=new Dictionary<string,string>();
            try
            {
                shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application",true));
                folder=shell.NameSpace("shell:AppsFolder");
                if(folder==null) return entries;
                items=folder.Items();
                int count=items.Count;
                for(int i=0;i<count;i++)
                {
                    dynamic item=items.Item(i);
                    if(item==null) continue;
                    try
                    {
                        string value=item.Path;
                        if(!Regex.IsMatch(value??"", @"^[a-z0-9.-]+_[a-z0-9]{13}![a-z0-9.-]+$",RegexOptions.IgnoreCase)) continue;
                        string name=AppLaunch.Canonical((string)item.Name??"");
                        string prior;
                        entries[name]=entries.TryGetValue(name,out prior) && prior!=value ? null : value;
                    }
                    finally {Marshal.ReleaseComObject(item);}
                }
                return entries;
            }
            catch(COMException) {return new Dictionary<string,string>();}
            finally
            {
                if(items!=null) Marshal.ReleaseComObject(items);
                if(folder!=null) Marshal.ReleaseComObject(folder);
                if(shell!=null) Marshal.ReleaseComObject(shell);
            }
        }

        internal static uint TryActivate(string app,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var pending=Prepare();
            pending.Wait(token);
            string id;
            if(!pending.Result.TryGetValue(app,out id)) return 0;
            if(id==null) throw new UserError("多个商店应用同名，请先打开目标应用");
            object manager=null;
            try
            {
                manager=Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C")));
                uint pid;
                token.ThrowIfCancellationRequested();
                return ((ActivationManager)manager).ActivateApplication(id,null,2,out pid)==0?pid:0;
            }
            catch(COMException) {return 0;}
            finally
            {
                if(manager!=null) Marshal.ReleaseComObject(manager);
            }
        }
    }
}