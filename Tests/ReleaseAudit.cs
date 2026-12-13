using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Resources;
using System.Security.Cryptography;
using System.Text;

internal static partial class Program
{
    // Read PE/CLR metadata and compiled WPF resources without attempting to execute
    // assembly code. A successful inspection is not a substitute for Windows UI tests.
    private static void InspectRelease(string path)
    {
        var bytes = File.ReadAllBytes(path);
        using var stream = new MemoryStream(bytes, writable:false);
        using var pe = new PEReader(stream);
        Check(pe.HasMetadata && pe.PEHeaders.IsExe &&
            pe.PEHeaders.PEHeader.Subsystem == Subsystem.WindowsGui, "managed Windows GUI");
        var cor = pe.PEHeaders.CorHeader;
        Check(cor.Flags.HasFlag(CorFlags.ILOnly) && !cor.Flags.HasFlag(CorFlags.Requires32Bit) &&
            cor.EntryPointTokenOrRelativeVirtualAddress != 0, "AnyCPU and CLR entry point");
        var md = pe.GetMetadataReader();
        var assembly = md.GetAssemblyDefinition();
        Check(md.GetString(assembly.Name)=="AILauncher" && assembly.Version==new Version(0,2,0,0), "release identity");
        var refs = md.AssemblyReferences.Select(h=>md.GetString(md.GetAssemblyReference(h).Name)).ToArray();
        Check(refs.Contains("PresentationFramework") && refs.Contains("PresentationCore") &&
            refs.Contains("System.Net.Http"), "required Windows framework references");
        var names=md.MemberReferences.Select(h=>md.GetString(md.GetMemberReference(h).Name))
            .Concat(md.MethodDefinitions.Select(h=>md.GetString(md.GetMethodDefinition(h).Name))).ToHashSet();
        Check(!new[]{"Kill","TerminateProcess","SendInput","SendKeys","keybd_event"}.Any(names.Contains),
            "no client termination or simulated keystroke calls");
        var descriptor=md.ManifestResources.Select(h=>md.GetManifestResource(h))
            .Single(item=>md.GetString(item.Name)=="AILauncher.g.resources");
        var resources=pe.GetSectionData(cor.ResourcesDirectory.RelativeVirtualAddress);
        var block=resources.GetReader(checked((int)descriptor.Offset), checked(cor.ResourcesDirectory.Size-(int)descriptor.Offset));
        var size=block.ReadInt32();
        using var data=new MemoryStream(block.ReadBytes(size),writable:false);
        using var reader=new ResourceReader(data);
        var keys=new HashSet<string>();
        var enumerator=reader.GetEnumerator();
        while(enumerator.MoveNext()) keys.Add((string)enumerator.Key);
        foreach(string key in new[]{"app.baml","launcher.ico","launcher.png","views/mainwindow.baml",
            "views/demoicons.baml","views/settingsdialog.baml","views/entryeditordialog.baml","views/replydialog.baml"})
        {
            Check(keys.Contains(key),"embedded WPF resource: "+key);
            reader.GetResourceData(key,out _,out byte[] content);
            Check(content.Length>32,"nonempty WPF resource: "+key);
        }
        var raw=Encoding.UTF8.GetString(bytes);
        Check(raw.Contains("asInvoker") && raw.Contains("PerMonitorV2"),"normal user and per-monitor DPI manifest");
        Console.WriteLine("PASS: PE and CLR entry, version, dependencies, 8 embedded WPF resources and Windows manifest");
        Console.WriteLine("SHA-256: "+Convert.ToHexString(SHA256.HashData(bytes))+"  "+Path.GetFileName(path));
    }
}
