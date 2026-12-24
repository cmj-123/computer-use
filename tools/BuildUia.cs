using System;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;

// Import the system UI Automation interfaces at build time. The compiler
// embeds only the interfaces used by the assistant. No SDK or COM registration.
internal sealed class BuildUia : ITypeLibImporterNotifySink
{
    [DllImport("oleaut32.dll", CharSet=CharSet.Unicode, PreserveSig=false)]
    static extern void LoadTypeLibEx(string dll, int kind, [MarshalAs(UnmanagedType.Interface)] out object library);

    public void ReportEvent(ImporterEventKind kind, int code, string message)
    {
        if (kind == ImporterEventKind.ERROR_REFTOINVALIDTYPELIB) throw new InvalidOperationException(message);
    }
    public Assembly ResolveRef(object typeLib) { return null; }

    public static void Main(string[] args)
    {
        try { Build(args); }
        catch (Exception ex) { Console.Error.WriteLine(ex.GetType().Name + " " + ex.Message); Environment.ExitCode=1; }
    }

    static void Build(string[] args)
    {
        object library;
        LoadTypeLibEx(Path.Combine(Environment.SystemDirectory, "UIAutomationCore.dll"), 2, out library);
        var name = Path.GetFullPath(args[0]);
        AssemblyBuilder assembly = new TypeLibConverter().ConvertTypeLibToAssembly(library, name,
            TypeLibImporterFlags.ImportAsX64, new BuildUia(), null, null, "NativeUia", null);
        assembly.Save(Path.GetFileName(name));
    }
}
