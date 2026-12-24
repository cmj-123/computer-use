using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace ComputerUse
{
    // A separate recipient process, using the documented Windows file-drop
    // contract. It displays only the filename, never opens or executes it.
    sealed class DropProbe : Form
    {
        [DllImport("shell32.dll")] static extern void DragAcceptFiles(IntPtr window,bool enabled);
        [DllImport("shell32.dll",CharSet=CharSet.Unicode)] static extern uint DragQueryFile(IntPtr h,uint i,StringBuilder name,uint count);
        [DllImport("shell32.dll")] static extern void DragFinish(IntPtr h);
        readonly Label status=new Label {Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleCenter,Font=new Font("Segoe UI",18)};
        protected override CreateParams CreateParams
        {
            get { var cp=base.CreateParams; cp.ExStyle|=0x10; return cp; }
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            DragAcceptFiles(Handle,true);

        }
        protected override void WndProc(ref Message msg)
        {
            if(msg.Msg!=0x233) {base.WndProc(ref msg);return;}
            try
            {
                var path=new StringBuilder(32768);
                if(DragQueryFile(msg.WParam,0,path,32768)>0)
                {
                    string file=Path.GetFileName(path.ToString());
                    if(System.Text.RegularExpressions.Regex.IsMatch(file,@"^Note-[0-9]{4}\.txt$"))
                    {
                        status.Text="Received "+file;
                        BackColor=Color.LightGreen;
                        Text=Text.Split(' ')[0]+" received "+file;
                    }
                }
            }
            finally {DragFinish(msg.WParam);}
        }
        internal static int Run(string tag)
        {
            if(!System.Text.RegularExpressions.Regex.IsMatch(tag,"^[a-f0-9]{7}$")) return 1;
            using(var win=new DropProbe {Text="Drop"+tag,Width=720, Height=400,StartPosition=FormStartPosition.CenterScreen})
            {
                win.status.Text="Drop"+tag+" · Drop file here";win.Controls.Add(win.status);
                using(var timer=new Timer {Interval=170000})
                {
                    timer.Tick+=delegate {win.Close();};timer.Start();Application.Run(win);
                }
            }
            return 0;
        }
    }
}