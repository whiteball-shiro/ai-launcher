using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AILauncher.Models;
using AILauncher.Services;

internal static partial class Program
{
    private static int _checks;
    private static void Check(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException("Failed: " + label);
        _checks++;
    }

    private static async Task Main(string[] args)
    {
        if (args.Length > 0) InspectRelease(args[0]);
        Hover();
        Config();
        Entries();
        Layouts();
        await SessionLifecycle();
        Relay();
        await LocalApi();
        Console.WriteLine("PASS: " + _checks + " independent assertions");
    }

    private static void Hover()
    {
        var timer = new HoverGate();
        Check(!timer.Take("a", 5000), "no stray firing");
        timer.Enter("a", 1000);
        Check(!timer.Take("a", 3999), "nothing at 2999 ms");
        Check(timer.Take("a", 4000), "launch exactly at threshold");
        Check(!timer.Take("a", 4001), "one fire per dwell");
        timer.Enter("a", 1000);
        timer.Cancel();
        Check(!timer.Take("a", 4100), "leave cancels");
        timer.Enter("a", 1000);
        timer.Enter("b", 3850);
        Check(!timer.Take("b", 4000), "no transferred dwell");
        Check(timer.Take("b", 6850), "new dwell complete");
        timer.Enter("a", 0);
        Check(!timer.Take("b", 4000) && timer.ActiveId == null, "data context mismatch");
        timer.Enter("a", 9000);
        Check(timer.Progress(8500) == 0 && timer.Progress(10500) == .5 && timer.Progress(15000) == 1, "monotonic progress clamp");
        Console.WriteLine("PASS: hover threshold, cancellation, race, re-entry");
    }

    private static void Config()
    {
        var folder = Path.Combine(Path.GetTempPath(), "halo-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var service = new ConfigService(folder);
            var config = service.Load();
            Check(config.Entries.Count == 0 && !File.Exists(service.ConfigFilePath), "clean first start");
            File.WriteAllText(service.ConfigFilePath, """
                {"CloseBehavior":"Exit","SelectedAppId":"legacy","Entries":[
                 {"Id":"legacy","Name":"ChatGPT","AccentColor":"#10A37F","LaunchType":1,"Target":"C:\\Apps\\ChatGPT.exe","Description":"keep"},
                 {"Id":"office","Name":"Word","AccentColor":"#75aab0","LaunchType":2,"Target":"C:\\Apps\\Word.lnk"}]}
                """);
            config = service.Load();
            Check(config.SelectedAppId == "legacy" && config.CloseBehavior == "Exit", "old preferences");
            Check(config.Entries.Count == 2 && config.Entries[0].IsAi && !config.Entries[1].IsAi, "category migration");
            Check(config.Entries[0].Description == "keep" && config.Entries[0].AccentColor == "#10A37F", "preserve entry metadata");
            Check(config.Workbench.AutoArrange && config.Workbench.HoverLaunch && config.Workbench.Motion, "missing defaults");
            config.Entries[0].Selected = true;
            config.Entries[0].Managed = true;
            config.Entries[0].Problem = "SECRET TEST PROBLEM";
            config.Entries[0].LocalEndpoint = "http://127.0.0.1:1234/v1";
            config.Entries[0].LocalModel = "local-model";
            config.Workbench.Gradient = false;
            config.Workbench.Angle = 315;
            config.Workbench.Layout = LayoutMode.Focus;
            config.Workbench.LaunchGroup.AddRange(new[] { "legacy", "office" });
            config.Workbench.Zones.Add(new SavedZone { EntryId = "office", Width = .5, Height = 1 });
            var clone = config.Workbench.Clone();
            clone.Zones[0].Width = .25;
            Check(config.Workbench.Zones[0].Width == .5, "zone edits do not leak before dialog save");
            clone.Zones.Clear();
            clone.Angle = 15;
            Check(config.Workbench.Zones.Count == 1 && config.Workbench.Angle == 315, "dialog cancel isolated");
            service.Save(config);
            Check(File.Exists(service.ConfigFilePath + ".bak"), "reversible migration");
            string json = File.ReadAllText(service.ConfigFilePath);
            Check(!json.Contains("SECRET TEST PROBLEM") && !json.Contains("\"Selected\"") && !json.Contains("Managed"), "no transient data saved");
            config = service.Load();
            Check(config.Workbench.Angle == 315 && !config.Workbench.Gradient && config.Workbench.Layout == LayoutMode.Focus, "theme and layout restore");
            Check(config.Workbench.Zones.Count == 1 && config.Workbench.LaunchGroup.Count == 2, "groups and zones restore");
            Check(config.Entries[0].HasLocalModel && !config.Entries[0].Managed, "model vs session state");
            config.Entries.Clear();
            service.Save(config);
            config = service.Load();
            Check(config.Entries.Count == 0 && config.Workbench.LaunchGroup.Count == 0 && config.Workbench.Zones.Count == 0, "last removal stays empty");
            File.WriteAllText(service.ConfigFilePath, "{bad");
            var fallback = service.Load();
            Check(fallback.Entries.Count == 2 && service.Warning != null, "backup fallback");
            service.Save(fallback);
            Check(File.ReadAllText(Directory.GetFiles(folder, "*.corrupt-*").Single()) == "{bad", "broken file preserved");
            File.WriteAllText(service.ConfigFilePath, """{"Entries":[null,{"Id":"a"},{"Id":"a"}],"Workbench":{"Angle":-1,"Gap":500,"PrimaryPercent":5,"Columns":0,"ColorA":"bad","Layout":99,"Zones":[null],"LaunchGroup":["z","a","a"]}}""");
            config = service.Load();
            Check(config.Entries.Count == 2 && config.Entries[0].Id != config.Entries[1].Id, "duplicate ids repaired");
            Check(config.Workbench.Gap == 40 && config.Workbench.Angle == 359 && config.Workbench.Columns == 1 &&
                config.Workbench.PrimaryPercent == 30 && config.Workbench.Layout == LayoutMode.Balanced, "range repair");
            Check(config.Workbench.ColorA == WorkbenchSettings.DefaultStart && config.Workbench.LaunchGroup.Count == 1 &&
                config.Workbench.Zones.Count == 0 && config.Workbench.HoverLaunch, "missing and malformed settings");
            Check(!Directory.EnumerateFiles(folder, "*.tmp").Any(), "no abandoned config temporary files");
        }
        finally { Directory.Delete(folder, true); }
        Console.WriteLine("PASS: legacy config, backup and corruption recovery, preferences, privacy");
    }

    private static void Entries()
    {
        Check(EntryRules.IsAiClient("通义", "", LaunchType.Shortcut), "Chinese candidate");
        Check(!EntryRules.IsAiClient("Word", @"C:\ChatGPT\Word.exe", LaunchType.Executable), "ignore parent folder");
        Check(!EntryRules.IsAiClient("卸载 Claude", "Claude", LaunchType.Executable), "no uninstaller");
        Check(EntryRules.Glyph("🌍文档") == "🌍文", "surrogate-safe fallback glyph");
        Check(WorkbenchSettings.SanitizeHex(" #aBC012 ", null) == "#ABC012", "hex normalization");
        Check(WorkbenchSettings.SanitizeHex("#abc", null) == null && WorkbenchSettings.SanitizeHex("A1B2C!", null) == null, "reject bad colors");
        string error;
        Check(EntryRules.IsNetworkPath(@"\\server\share\App.exe") && EntryRules.IsNetworkPath(" //server/share/App.exe") &&
            !EntryRules.IsNetworkPath(@"C:\Office\Word.exe"), "reject direct network files before probing");
        Check(!EntryRules.IsValidTarget(null, out error) && error.Length > 0, "no null entry");
        Check(!EntryRules.IsValidTarget(new AppEntry { LaunchType=LaunchType.Url, Target="file:///etc/hosts" }, out error), "reject non-web URL");
        Check(EntryRules.IsValidTarget(new AppEntry { LaunchType=LaunchType.Url, Target="https://example.com" }, out error), "legacy URL");
        Check(!EntryRules.IsValidTarget(new AppEntry { LaunchType=LaunchType.AppUserModelId, Target="bad\"id" }, out error), "reject invalid ID");
        Check(!EntryRules.IsValidTarget(new AppEntry { LaunchType=LaunchType.Executable, Target="missing-file.exe" }, out error), "no relative path");
        Check(EntryRules.SameTarget(new AppEntry { Target="FOO" }, new AppEntry { Target="foo " }), "normalized duplicate target");
        var modelA = new AppEntry {Category=AppEntry.Ai, Name="Research", Target="Local", LocalEndpoint="http://localhost:1234/v1", LocalModel="alpha"};
        var modelB = modelA.Clone();
        modelB.Name="Reviewer";
        modelB.LocalEndpoint="http://127.0.0.1:1234/v1/chat/completions";
        Check(EntryRules.IsDuplicate(modelA, modelB), "equivalent endpoints rejected");
        modelB.LocalModel="beta";
        Check(!EntryRules.IsDuplicate(modelA, modelB), "two named models may share one local runner");
        modelB.Name="Research";
        Check(EntryRules.IsDuplicate(modelA, modelB), "shared runner requires distinct names");
        var root = Path.Combine(Path.GetTempPath(), "halo " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string exe = Path.Combine(root,"工作 文档.EXE"), link = Path.Combine(root,"快捷方式.lnk");
            File.WriteAllText(exe,""); File.WriteAllText(link,"");
            Check(EntryRules.IsValidTarget(new AppEntry { LaunchType=LaunchType.Executable, Target=exe },out error), "existing executable path");
            Check(EntryRules.IsValidTarget(new AppEntry { LaunchType=LaunchType.Shortcut, Target=link },out error), "existing shortcut");
            Check(!EntryRules.IsValidTarget(new AppEntry { LaunchType=LaunchType.Executable, Target=link },out error), "type mismatch");
        }
        finally { Directory.Delete(root, true); }
        Console.WriteLine("PASS: application selection, shortcuts, duplicate paths and theme validation");
    }

    private static void Layouts()
    {
        int scenarios = 0;
        var workAreas = new[] {
            new Rectangle(0,0,1920,1040), new Rectangle(-2560,-60,2560,1400),
            new Rectangle(1920,0,1080,1850), new Rectangle(42,65,1366,687),
            new Rectangle(0,0,1600,1000), new Rectangle(-320,0,320,640),
            new Rectangle(0,0,7680,2160), new Rectangle(0,0,136,87)
        };
        foreach (var screen in workAreas)
        foreach (LayoutMode mode in Enum.GetValues(typeof(LayoutMode)))
        foreach (int gap in new[] { 0, 12, 40 })
        foreach (double scale in new[] { 1.0, 1.25, 2.0 })
        for (int n = 0; n <= 24; n++)
        {
            var options = new WorkbenchSettings { Layout=mode, Gap=gap, Columns=(n % 6) + 1, PrimaryPercent=n % 2 == 0 ? 30 : 75 };
            string[] ids = Enumerable.Range(0,n).Select(i=>i.ToString()).ToArray();
            var cells = LayoutEngine.Calculate(screen, ids, options, scale);
            string label = mode + ", n=" + n + ", gap=" + gap + ", scale=" + scale + ", work=" + screen;
            Check(cells.Length == n, "all windows assigned: " + label);
            Check(cells.All(c=>screen.Contains(c) && c.Width>0 && c.Height>0), "inside work area: " + label);
            Check(!cells.Where((cell, i) => cells.Skip(i+1).Any(other=>other.IntersectsWith(cell))).Any(), "non-overlap: " + label);
            scenarios++;
        }
        var landscape = new Rectangle(-1920,0,1920,1040);
        var left = new Rectangle(-1920,0,960,1040);
        var right = new Rectangle(-960,0,960,1040);
        var custom = new WorkbenchSettings { Layout=LayoutMode.Custom };
        custom.Zones.Add(LayoutEngine.Capture("a",landscape,left));
        custom.Zones.Add(LayoutEngine.Capture("b",landscape,right));
        var newScreen = new Rectangle(0,30,2560,1400);
        var projected = LayoutEngine.Calculate(newScreen,new[] {"b","a"},custom);
        Check(projected[0] == new Rectangle(1280,30,1280,1400) && projected[1] == new Rectangle(0,30,1280,1400), "saved layout follows app ID and resolution");
        Check(!LayoutEngine.HasSavedLayout(custom,new[] {"a","c"}), "unknown entries use fallback grid");
        Check(LayoutEngine.Capture("b",newScreen,left) == null, "reject off-monitor capture");
        Check(!new SavedZone { EntryId="a", X=double.NaN, Width=1, Height=1 }.IsValid, "non-finite rejected");
        Check(LayoutEngine.Calculate(landscape,new[]{"a","b"},new WorkbenchSettings())[0].Height > 1000, "two landscape apps side by side");
        var common = new WorkbenchSettings();
        Check(LayoutEngine.Calculate(new Rectangle(0,0,1600,1000),new[]{"a","b"},common)[0].Height > 960, "16:10 split left/right");
        Check(LayoutEngine.Calculate(new Rectangle(0,0,800,1280),new[]{"a","b"},common)[0].Width > 750, "portrait split top/bottom");
        Console.WriteLine("PASS: " + scenarios + " layout scenarios plus captured zones, negative origins and rotation");
    }

    private static void Relay()
    {
        var log = new HandoffLog();
        for(int i=0;i<22;i++) log.Record(new Handoff { From="A", To="B", Text="Text "+i });
        Check(log.Items.Count()==20 && log.Items.First().Text=="Text 21" && log.Items.Last().Text=="Text 2","bounded, newest first");
        var reviewed = log.Items.First();
        Check(reviewed.CanReceiveReply && !log.Receive(reviewed,"  ") && !log.Receive(reviewed,new string('x',32001)), "manual reply input bounds");
        Check(log.Receive(reviewed,"已审核的回复") && reviewed.Result=="已审核的回复" && reviewed.Text=="Text 21","manual reply preserves original");
        Check(!log.Receive(reviewed,"overwrite") && !reviewed.CanReceiveReply,"manual result cannot be overwritten");
        var stale=log.Items.Last();
        log.Clear();
        Check(!log.Items.Any() && !log.Receive(stale,"late reply"),"session clear prevents a stale reply");
        try { log.Record(new Handoff {Text=new string('a',32001)}); Check(false,"length limit"); }
        catch(ArgumentException) { Check(true,"length limit"); }
        var original = new Handoff {Text="original",Result=new string('x',95)+"🌍 reply"};
        log.Record(original);
        Check(original.HasResult && original.Text=="original" && original.Summary.Length==95 && original.ActionText=="接力", "retain both texts, Unicode summary edge");
        try { log.Record(new Handoff {Text="test",Result=new string('z',32001)}); Check(false,"reply bound"); }
        catch(ArgumentException) { Check(true,"reply bound"); }
        Uri normalized;
        foreach(var value in new[] { "http://localhost:1234/v1", "http://127.0.0.1:11434/v1/chat/completions", "http://[::1]:1234/" })
            Check(LocalModelClient.TryEndpoint(value,out normalized) && normalized.IsLoopback &&
                normalized.AbsolutePath=="/v1/chat/completions" && normalized.Host!="localhost", "loopback normalized: "+value);
        foreach(var value in new[] { "", "file:///tmp/model", "https://example.com/v1", "http://127.0.0.1:1234/admin", "http://user:pass@localhost:7890",
            "http://localhost:1234/v1?token=abc", "http://localhost:1234/v1#x", "http://localhost.example/v1", "http://[::2]:8000/v1", "http://localhost:0" })
            Check(!LocalModelClient.TryEndpoint(value,out normalized),"non-local or unexpected endpoint denied");
        Console.WriteLine("PASS: handoff ledger and local endpoint restrictions");
    }

    private static async Task LocalApi()
    {
        using var server = new TcpListener(IPAddress.Loopback,0);
        server.Start();
        var endpoint = "http://127.0.0.1:"+((IPEndPoint)server.LocalEndpoint).Port+"/v1";
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var token = timeout.Token;
        string text = "Only my reviewed draft. 中文 “quotes”\nline two.";
        async Task<string> Respond(string status, string payload, string headers="")
        {
            using var conn = await server.AcceptTcpClientAsync(token);
            using var stream = conn.GetStream();
            var head=new List<byte>();
            byte[] one=new byte[1];
            do
            {
                if(await stream.ReadAsync(one,token)==0) throw new IOException("Unexpected EOF");
                head.Add(one[0]);
            } while(head.Count<4 || head[^4]!=13 || head[^3]!=10 || head[^2]!=13 || head[^1]!=10);
            var lines=Encoding.ASCII.GetString(head.ToArray()).Split("\r\n");
            Check(lines[0]=="POST /v1/chat/completions HTTP/1.1","correct request");
            Check(!lines.Any(line=>line.StartsWith("Authorization",StringComparison.OrdinalIgnoreCase)),"no auth sent");
            int length=int.Parse(lines.First(line=>line.StartsWith("Content-Length:",StringComparison.OrdinalIgnoreCase)).Split(':')[1]);
            var content=new byte[length];
            await stream.ReadExactlyAsync(content,token);
            var response=Encoding.UTF8.GetBytes(payload);
            var prefix=Encoding.ASCII.GetBytes("HTTP/1.1 "+status+"\r\nContent-Type: application/json\r\nConnection: close\r\n"+headers+"Content-Length: "+response.Length+"\r\n\r\n");
            await stream.WriteAsync(prefix,token);
            await stream.WriteAsync(response,token);
            return Encoding.UTF8.GetString(content);
        }

        var handler=Respond("200 OK","""{"choices":[{"message":{"role":"assistant","content":"检查完成"}}]}""");
        var reply=await LocalModelClient.CompleteAsync(endpoint,"local-model",text,token);
        Check(reply=="检查完成","response round trip");
        using var sent=JsonDocument.Parse(await handler);
        Check(sent.RootElement.GetProperty("messages").GetArrayLength()==1 &&
            sent.RootElement.GetProperty("messages")[0].GetProperty("content").GetString()==text, "only current body transmitted");
        Check(sent.RootElement.GetProperty("model").GetString()=="local-model" &&
            !sent.RootElement.GetProperty("stream").GetBoolean(),"model and stream flag");

        handler=Respond("302 Found","","Location: "+endpoint+"/redirect\r\n");
        try { await LocalModelClient.CompleteAsync(endpoint,"local-model",text,token); Check(false,"redirect blocked"); }
        catch(InvalidOperationException ex) { Check(ex.Message.Contains("302"),"redirect blocked"); }
        await handler;
        Check(!server.Pending(),"no redirected call");
        handler=Respond("200 OK","""{"choices":[]}""");
        try { await LocalModelClient.CompleteAsync(endpoint,"local-model",text,token); Check(false,"empty response"); }
        catch(InvalidOperationException) { Check(true,"empty response"); }
        await handler;
        handler=Respond("200 OK","{\"choices\":[{\"message\":{\"content\":\""+new string('x',32001)+"\"}}]}");
        try { await LocalModelClient.CompleteAsync(endpoint,"local-model",text,token); Check(false,"oversize reply"); }
        catch(InvalidOperationException ex) { Check(ex.Message.Contains("32000"),"oversize reply refused"); }
        await handler;
        handler=Respond("503 Service Unavailable", """{"error":"do not echo local diagnostics"}""");
        try { await LocalModelClient.CompleteAsync(endpoint,"local-model",text,token); Check(false,"503"); }
        catch(InvalidOperationException ex) { Check(ex.Message.Contains("503") && !ex.Message.Contains("echo"), "service error without data leakage"); }
        await handler;
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        try { await LocalModelClient.CompleteAsync(endpoint,"local-model",text,cancelled.Token); Check(false,"cancellation"); }
        catch(OperationCanceledException) { Check(true,"cancellation"); }
        Console.WriteLine("PASS: local-only HTTP integration with synthetic server: content, redirect, empty and oversized reply, server error, cancellation");
    }
}
