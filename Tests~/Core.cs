using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MobilePublisher;

// Test-only adapter. Build the production Editor assembly against Unity's own JsonUtility.
namespace UnityEngine
{
    internal static class JsonUtility
    {
        static readonly JsonSerializerOptions Fields = new JsonSerializerOptions { IncludeFields = true };
        public static string ToJson(object item) => JsonSerializer.Serialize(item, Fields);
        public static T FromJson<T>(string json) => JsonSerializer.Deserialize<T>(json, Fields);
    }
}

sealed class GitHubFixture : HttpMessageHandler
{
    public bool IsPrivate = true;
    public bool BadUpload;
    public string Dispatch;
    public List<string> Stages = new List<string>();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        var path = request.RequestUri.AbsolutePath;
        Stages.Add(request.Method + " " + path);
        string json;
        if (request.Method == HttpMethod.Delete)
            json = "";
        else if (path.EndsWith("dispatches"))
        {
            Dispatch = await request.Content.ReadAsStringAsync(token);
            json = "{\"html_url\":\"https://github.com/org/private/actions/runs/5\"}";
        }
        else if (path.EndsWith("/assets"))
        {
            var bytes = await request.Content.ReadAsByteArrayAsync(token);
            if (bytes.Length == 0) throw new Exception("Missing upload body.");
            json = BadUpload ? "{\"state\":\"failed\"}" : "{\"id\":42,\"state\":\"uploaded\"}";
        }
        else if (path.EndsWith("/releases"))
        {
            var draft = JsonDocument.Parse(await request.Content.ReadAsStringAsync(token)).RootElement;
            if (!draft.GetProperty("draft").GetBoolean()) throw new Exception("Expected a draft.");
            json = "{\"id\":22,\"upload_url\":\"https://uploads.github.com/repos/org/private/releases/22/assets{?name,label}\"}";
        }
        else if (path.EndsWith(".yml"))
            json = "{\"state\":\"active\"}";
        else
            json = "{\"private\":" + (IsPrivate ? "true" : "false") + ",\"full_name\":\"org/private\",\"default_branch\":\"main\"}";
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) };
    }
}

class Core
{
    static int checks;
    static void Check(bool result, string reason)
    {
        if (!result) throw new Exception(reason);
        Console.WriteLine("PASS " + reason);
        ++checks;
    }

    static async Task Main()
    {
        var root = Directory.CreateTempSubdirectory("ump-tests-");
        try { await Run(root.FullName); }
        finally { root.Delete(true); }
    }

    static async Task Run(string root)
    {
        var scene = Path.Combine(root, "test.unity");
        File.WriteAllText(scene, "placeholder");
        var p = new ReleasePlan { Target = Platform.Android, Version = "1.2.3", Build = "31",
            Identifier = "org.example.test", Root = root, Scenes = new[] { scene }, CanBuild = true,
            Repository = "org/private", Mode = Delivery.Local };
        Check(!p.Problems().Any(), "Local build needs no credentials");
        Check(p.Next("29", "30") == "31", "Counter chooses highest existing value");
        Check(!ReleasePlan.ValidBuild("01") && !ReleasePlan.ValidBuild("2100000001"), "Counter bounds");
        Check(!ReleasePlan.ValidRepo("https://other/owner/test") && !ReleasePlan.ValidRepo("a/../repo"),
            "Reject non-GitHub paths");
        p.Mode = Delivery.Verify;
        Check(p.Problems().Count() == 2, "Remote Android requires signing settings and authentication");
        p.HasToken = p.SignedAndroid = true;
        p.Build = "../bad";
        Check(p.Problems().Any(), "Reject invalid build paths");
        p.Build = "31";
        Directory.CreateDirectory(p.OutputDir);
        Check(p.Problems().Any() && p.Next("29", "30") == "32", "Existing output reserved");
        File.WriteAllText(p.Player, "fixture");
        p.Reuse = true;
        Check(!p.Problems().Any(), "Explicit reuse only");
        var handler = new GitHubFixture { IsPrivate = false };
        using var client = new GitHubDelivery(p.Repository, "fixture", handler);
        try { await client.Check(p); throw new Exception("Allowed public repo."); }
        catch (InvalidOperationException) { Check(handler.Stages.Count == 1, "Public repository blocked before upload"); }
        handler.IsPrivate = true;
        await client.Check(p);
        string link = await client.Deliver(p, _ => { });
        var payload = JsonDocument.Parse(handler.Dispatch).RootElement;
        Check(link.EndsWith("runs/5") && payload.GetProperty("ref").GetString() == "main",
              "Dispatch on default branch");
        var inputs = payload.GetProperty("inputs");
        Check(inputs.GetProperty("mode").GetString() == "verify" && inputs.GetProperty("asset").GetString() == "42"
            && inputs.GetProperty("digest").GetString().Length == 64, "Verify payload and digest");
        handler.BadUpload = true;
        try { await client.Deliver(p, _ => { }); throw new Exception("Allowed failed transfer."); }
        catch (IOException) { Check(handler.Stages.Last() == "DELETE /repos/org/private/releases/22", "Incomplete draft cleaned up"); }
        p.Target = Platform.IOS;
        p.Mode = Delivery.Upload;
        Directory.CreateDirectory(p.Player);
        var key = Path.Combine(p.Player, "key.p8");
        File.WriteAllText(key, "stub");
        try { Transfer.InspectFolder(p.Player); throw new Exception("Leaked key."); }
        catch (IOException) { Check(true, "Export with private key blocked"); }
        File.Delete(key);
        File.WriteAllText(Path.Combine(p.Player, "Info.plist"), "fixture");
        handler.BadUpload = false;
        await client.Deliver(p, _ => { });
        Check(handler.Dispatch.Contains("\"platform\":\"ios\"") && handler.Dispatch.Contains("\"mode\":\"upload\""),
              "Pack and dispatch iOS fixture");
        Check(!Directory.EnumerateFiles(p.OutputDir, "*.tar.gz").Any() && Directory.Exists(p.Player),
              "Temporary archive removed, export retained");
        Console.WriteLine(checks + " assertions passed");
    }
}
