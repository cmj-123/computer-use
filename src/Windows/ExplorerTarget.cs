using System;
using System.IO;
using System.Drawing;
using NativeUia;
using System.Linq;
using System.Text.RegularExpressions;

namespace ComputerUse
{
    internal sealed class ExplorerTarget
    {
        readonly WindowSurface surface;
        readonly string folder, file;
        readonly long size;
        readonly DateTime modified;
        internal bool IsFolder { get { return file==null; } }
        internal string Name { get { return IsFolder ? Path.GetFileName(folder) : Path.GetFileName(file); } }

        internal static bool CopyRequested(string task)
        {
            return Regex.IsMatch(task??"", @"复制|拷贝|拖放|拖动|拖到|拖进|拖拽|粘贴|\b(copy|drag|paste)\b",RegexOptions.IgnoreCase);
        }

        internal static bool ValidName(string value)
        {
            return !String.IsNullOrWhiteSpace(value) && value.Trim()==value && !value.EndsWith(".") &&
                value.IndexOfAny(Path.GetInvalidFileNameChars())<0 && !Regex.IsMatch(value,@"^(con|prn|aux|nul|com\d|lpt\d)(\.|$)",RegexOptions.IgnoreCase);
        }

        static string Folder(WindowSurface target,string name)
        {
            if (!target.Isolated || target.Kind!="CabinetWClass" || !target.Matches())
                throw new TargetChanged("需要已识别的资源管理器窗口");
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application",true));
            dynamic windows=shell.Windows();
            string result=null;
            for (int i=0;i<windows.Count;i++)
            {
                dynamic w=windows.Item(i);
                if (w==null || new IntPtr((long)w.HWND)!=target.Root) continue;
                if (result!=null) throw new TargetChanged("请使用单独的文件夹窗口");
                dynamic directory=w.Document.Folder;
                result=(string)directory.Self.Path;
                if (String.IsNullOrEmpty(result) || !Regex.IsMatch(result,@"^[A-Za-z]:\\") ||
                    new DriveInfo(Path.GetPathRoot(result)).DriveType!=DriveType.Fixed)
                    throw new TargetChanged("仅支持本地固定磁盘文件夹");
                if (name!=null)
                {
                    if (!ValidName(name)) throw new TargetChanged("需要单个文件名");
                    dynamic item=directory.ParseName(name);
                    if (item==null || (bool)item.IsFolder || !(bool)item.IsFileSystem ||
                        !String.Equals((string)item.Path,Path.Combine(result,name),StringComparison.OrdinalIgnoreCase))
                        throw new TargetChanged("文件已变化，请重新观察");
                }
            }
            if (result==null) throw new TargetChanged("文件夹暂不可用");
            for (var dir=new DirectoryInfo(result);dir!=null;dir=dir.Parent)
                if ((dir.Attributes & FileAttributes.ReparsePoint)!=0) throw new TargetChanged("不跟随重定向目录");
            return result;
        }
        internal ExplorerTarget(WindowSurface target,string name,Point point,bool infer=false)
        {
            surface=target;
            folder=Folder(target,null);
            if (name!=null && !ValidName(name)) throw new TargetChanged("需要单个文件名");
            var client=ControlTarget.CreateClient();
            var root=client.ElementFromHandle(target.Root);
            var nodes=root.FindAll(TreeScope.TreeScope_Descendants,client.CreatePropertyCondition(30003,50007));
            if(name==null)
            {
                var lists=root.FindAll(TreeScope.TreeScope_Descendants,client.CreatePropertyCondition(30003,50008));
                bool inside=false;
                for(int i=0;i<lists.Length;i++)
                {
                    var list=lists.GetElement(i);
                    var r=list.CurrentBoundingRectangle;
                    if (list.CurrentProcessId==target.Pid && list.CurrentIsOffscreen==0 && list.CurrentIsEnabled!=0 &&
                        Rectangle.FromLTRB(r.left,r.top,r.right,r.bottom).Contains(point)) inside=true;
                }
                if(!inside) throw new TargetChanged("请拖到文件夹内容区的空白位置");
            }
            int hits=0;
            string displayed=null;
            for (int i=0;i<nodes.Length;i++)
            {
                var node=nodes.GetElement(i);
                var r=node.CurrentBoundingRectangle;
                if (!Rectangle.FromLTRB(r.left,r.top,r.right,r.bottom).Contains(point) ||
                    node.CurrentProcessId!=target.Pid || node.CurrentIsEnabled==0 || node.CurrentIsOffscreen!=0) continue;
                if(name==null && !infer) throw new TargetChanged("目标不是空白区域");
                hits++; displayed=node.CurrentName;
            }
            if(infer && name==null && hits==1 && ValidName(displayed)) name=displayed;
            if(name==null) return;
            if(hits!=1 || String.IsNullOrEmpty(displayed) ||
                (!String.Equals(displayed,name,StringComparison.OrdinalIgnoreCase) &&
                !String.Equals(displayed,Path.GetFileNameWithoutExtension(name),StringComparison.OrdinalIgnoreCase)))
                throw new TargetChanged("文件名与鼠标落点不一致，请重新定位");
            file=Path.Combine(folder,name);
            if(!File.Exists(file) || !String.Equals(displayed,name,StringComparison.OrdinalIgnoreCase))
            {
                if(!ValidName(displayed)) throw new TargetChanged("无法辨认文件名");
                var candidates=Directory.EnumerateFiles(folder,displayed+".*").Where(p=>
                    String.Equals(Path.GetFileNameWithoutExtension(p),displayed,StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(Path.GetFileName(p),displayed,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
                if(candidates.Length!=1 || (!String.Equals(displayed,name,StringComparison.OrdinalIgnoreCase) &&
                    !String.Equals(candidates[0],file,StringComparison.OrdinalIgnoreCase)))
                    throw new TargetChanged("文件扩展名不明确，请显示完整文件名");
                file=candidates[0];
            }
            if(Folder(target,Name)!=folder) throw new TargetChanged("文件夹已经切换");
            var info=new FileInfo(file);
            if (!info.Exists || (info.Attributes & (FileAttributes.ReparsePoint|FileAttributes.Hidden|FileAttributes.System))!=0)
                throw new TargetChanged("请使用普通可见文件");
            size=info.Length; modified=info.LastWriteTimeUtc;
        }
        internal void Check()
        {
            if (Folder(surface,IsFolder?null:Name)!=folder) throw new TargetChanged("文件夹已经切换");
            if (IsFolder) return;
            var info=new FileInfo(file);
            if (!info.Exists || info.Length!=size || info.LastWriteTimeUtc!=modified ||
                (info.Attributes & (FileAttributes.ReparsePoint|FileAttributes.Hidden|FileAttributes.System))!=0) throw new TargetChanged("文件发生变化");
        }
        internal void InspectMenu(Action check,ShellTransfer.CommandMenu prepared) { Check(); ShellTransfer.Resolve(file,true,check,prepared); Check(); }
        internal void DropTo(WindowSurface destination,Point point,Action check)
        {
            Check();
            string path=ShellTransfer.Resolve(file,false,check);
            FileDrop.Send(destination,point,path,delegate { Check(); check(); });
        }

        internal void CopyTo(ExplorerTarget destination,Action check)
        {
            if (IsFolder || destination==null || !destination.IsFolder || destination.folder==folder)
                throw new TargetChanged("请选择另一文件夹");
            string path=ShellTransfer.Resolve(file,false,check);
            Copy(path,destination.folder,delegate { Check(); destination.Check(); check(); },check);
            var copy=new FileInfo(Path.Combine(destination.folder,Name));
            if(!copy.Exists || copy.Length!=size) throw new TargetChanged("副本未通过大小核对，请勿重复提交");
        }
        internal static void Copy(string source,string directory,Action verify,Action check)
        {
            string dest=Path.Combine(directory,Path.GetFileName(source));
            if (File.Exists(dest) || Directory.Exists(dest)) throw new TargetChanged("已有同名文件，未覆盖");
            string temp=Path.Combine(directory,".computer-use-"+Guid.NewGuid().ToString("N")+".tmp");
            bool created=false;
            try
            {
                verify();
                using (var input=File.Open(source,FileMode.Open,FileAccess.Read,FileShare.Read))
                using (var output=File.Open(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    created=true;
                    var buffer=new byte[131072];
                    int n;
                    while ((n=input.Read(buffer,0,buffer.Length))>0) { check(); output.Write(buffer,0,n); }
                    output.Flush(true);
                    if (input.Length!=output.Length) throw new IOException();
                }
                verify();
                File.Move(temp,dest);
                created=false;
            }
            finally { if (created) File.Delete(temp); }
        }
    }
}