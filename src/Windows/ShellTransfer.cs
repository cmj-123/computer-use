using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Threading;

namespace ComputerUse
{
    // Read the Shell's own command table and transfer format. Never display
    // a modal menu on the user's foreground thread or use the OLE clipboard.
    internal static class ShellTransfer
    {
        [ComImport,Guid("000214E6-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface Folder
        {
            void ParseDisplayName(); void EnumObjects(); void BindToObject(); void BindToStorage();
            void CompareIDs(); void CreateViewObject(); void GetAttributesOf();
            void GetUIObjectOf(IntPtr owner,uint count,ref IntPtr child,ref Guid iid,IntPtr reserved,
                [MarshalAs(UnmanagedType.Interface)] out object result);
        }

        [ComImport,Guid("000214E4-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface Menu
        {
            [PreserveSig] int QueryContextMenu(IntPtr h,uint index,uint first,uint last,uint flags);
            void InvokeCommand();
            [PreserveSig] int GetCommandString(UIntPtr index,uint flags,IntPtr reserved,
                [Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder verb,uint max);
        }
        [DllImport("shell32.dll",CharSet=CharSet.Unicode,PreserveSig=false)]
        static extern void SHParseDisplayName(string path,IntPtr context,out IntPtr pidl,uint flags,IntPtr attrs);
        [DllImport("shell32.dll",PreserveSig=false)]
        static extern void SHBindToParent(IntPtr pidl,ref Guid iid,out Folder parent,out IntPtr child);
        [DllImport("user32.dll")] static extern IntPtr CreatePopupMenu();
        [DllImport("user32.dll")] static extern IntPtr CreateMenu();
        [DllImport("user32.dll")] static extern bool DestroyMenu(IntPtr menu);
        [DllImport("user32.dll")] static extern int GetMenuItemCount(IntPtr menu);
        [DllImport("user32.dll")] static extern uint GetMenuItemID(IntPtr menu,int position);
        [DllImport("user32.dll")] static extern uint GetMenuState(IntPtr menu,uint id,uint flags);
        [DllImport("shell32.dll",CharSet=CharSet.Unicode)] static extern uint DragQueryFile(IntPtr drop,uint index,StringBuilder name,uint capacity);
        [DllImport("ole32.dll")] static extern void ReleaseStgMedium(ref STGMEDIUM medium);

        [StructLayout(LayoutKind.Sequential)]
        struct DefaultContext
        {
            internal IntPtr Owner,Callback,FolderId,Parent;
            internal uint Count;
            internal IntPtr Items,Association;
            internal uint KeyCount;
            internal IntPtr Keys;
        }
        [DllImport("shell32.dll",PreserveSig=false)]
        static extern void SHCreateDefaultContextMenu(ref DefaultContext context,ref Guid iid,
            [MarshalAs(UnmanagedType.Interface)] out object menu);

        static object StandardMenu(Folder parent,IntPtr child)
        {
            // With cKeys=0 the Shell discovers installed third-party handlers.
            // Supply only the read-only COM interface registration, never the
            // file association or the wildcard class. We need default verbs only.
            using(var key=Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(@"Interface\{000214E4-0000-0000-C000-000000000046}",false))
            {
                if(key==null || Array.Exists(key.GetSubKeyNames(),n=>n.StartsWith("shell",StringComparison.OrdinalIgnoreCase)))
                    throw new COMException("No isolated command table");
                var context=new DefaultContext { Count=1,Items=Marshal.AllocCoTaskMem(IntPtr.Size),KeyCount=1 };
                context.Keys=Marshal.AllocCoTaskMem(IntPtr.Size);
                Marshal.WriteIntPtr(context.Keys,key.Handle.DangerousGetHandle());
                try
                {
                    Marshal.WriteIntPtr(context.Items,child);
                    context.Parent=Marshal.GetComInterfaceForObject(parent,typeof(Folder));
                    var iid=typeof(Menu).GUID;
                    object result;
                    SHCreateDefaultContextMenu(ref context,ref iid,out result);
                    return result;
                }
                finally
                {
                    if(context.Parent!=IntPtr.Zero) Marshal.Release(context.Parent);
                    Marshal.FreeCoTaskMem(context.Items);
                    Marshal.FreeCoTaskMem(context.Keys);
                }
            }
        }

        [DllImport("user32.dll")] static extern bool DeleteMenu(IntPtr menu,uint position,uint flags);
        internal sealed class CommandMenu : Microsoft.Win32.SafeHandles.SafeHandleZeroOrMinusOneIsInvalid
        {
            internal CommandMenu() : base(true) { SetHandle(CreateMenu()); }
            internal IntPtr Detach() { IntPtr h=handle; SetHandleAsInvalid(); return h; }
            protected override bool ReleaseHandle() { return DestroyMenu(handle); }
        }

        static bool HasCopy(Menu menu,IntPtr prepared)
        {
            IntPtr h=prepared==IntPtr.Zero?CreatePopupMenu():prepared;
            if(h==IntPtr.Zero) return false;
            try
            {
                if(menu.QueryContextMenu(h,0,1,0x6fff,0)<0) return false;
                int count=GetMenuItemCount(h);
                for(int i=0;i<count;i++)
                {
                    uint id=GetMenuItemID(h,i);
                    if(id<1 || id>0x6fff || (GetMenuState(h,id,0)&3)!=0) continue;
                    var verb=new StringBuilder(128);
                    if(menu.GetCommandString((UIntPtr)(id-1),4,IntPtr.Zero,verb,128)==0 &&
                        String.Equals(verb.ToString(),"copy",StringComparison.OrdinalIgnoreCase))
                    {
                        // Preserve the Shell-generated command, including its native
                        // identifier, flags and localized label. Exclude every other verb.
                        if(prepared!=IntPtr.Zero)
                            for(int n=count-1;n>=0;n--)
                                if(n!=i && !DeleteMenu(h,(uint)n,0x400)) return false;
                        return true;
                    }
                }
                return false;
            }
            finally { if(prepared==IntPtr.Zero) DestroyMenu(h); }
        }

        static string ReadDrop(IDataObject data)
        {
            var format=new FORMATETC {cfFormat=15,dwAspect=DVASPECT.DVASPECT_CONTENT,lindex=-1,tymed=TYMED.TYMED_HGLOBAL};
            STGMEDIUM medium;
            data.GetData(ref format,out medium);
            try
            {
                if(medium.tymed!=TYMED.TYMED_HGLOBAL || medium.unionmember==IntPtr.Zero ||
                    DragQueryFile(medium.unionmember,uint.MaxValue,null,0)!=1) return null;
                var name=new StringBuilder(32768);
                return DragQueryFile(medium.unionmember,0,name,32768)>0 ? name.ToString() : null;
            }
            finally { ReleaseStgMedium(ref medium); }
        }

        static string Read(string file,bool menu,IntPtr prepared)
        {
            IntPtr pidl=IntPtr.Zero,child;
            Folder parent=null; object obj=null;
            try
            {
                SHParseDisplayName(file,IntPtr.Zero,out pidl,0,IntPtr.Zero);
                var iid=typeof(Folder).GUID;
                SHBindToParent(pidl,ref iid,out parent,out child);
                if(menu) { obj=StandardMenu(parent,child); return HasCopy((Menu)obj,prepared)?file:null; }
                iid=typeof(IDataObject).GUID;
                parent.GetUIObjectOf(IntPtr.Zero,1,ref child,ref iid,IntPtr.Zero,out obj);
                return ReadDrop((IDataObject)obj);
            }
            finally
            {
                if(obj!=null) Marshal.ReleaseComObject(obj);
                if(parent!=null) Marshal.ReleaseComObject(parent);
                if(pidl!=IntPtr.Zero) Marshal.FreeCoTaskMem(pidl);
            }
        }
        internal static string Resolve(string file,bool menu,Action check,CommandMenu prepared=null)
        {
            check();
            string result=null;
            var worker=new Thread(delegate() {
                bool held=false;
                try
                {
                    if(prepared!=null) prepared.DangerousAddRef(ref held);
                    result=Read(file,menu,held?prepared.DangerousGetHandle():IntPtr.Zero);
                }
                catch(ObjectDisposedException) {}
                catch(COMException) {}
                catch(InvalidCastException) {}
                catch(UnauthorizedAccessException) {}
                catch(System.Security.SecurityException) {}
                finally { if(held) prepared.DangerousRelease(); }
            }) { IsBackground=true };
            worker.SetApartmentState(ApartmentState.STA);
            worker.Start();
            var timer=System.Diagnostics.Stopwatch.StartNew();
            while(!worker.Join(50))
            {
                check();
                if(timer.ElapsedMilliseconds>3500) throw new TargetChanged("资源管理器未及时响应");
            }
            check();
            if(!String.Equals(result,file,StringComparison.OrdinalIgnoreCase))
                throw new TargetChanged(menu?"系统菜单未提供复制命令":"系统拖放数据和源文件不一致");
            return result;
        }
    }
}