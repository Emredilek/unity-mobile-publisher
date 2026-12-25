using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

namespace MobilePublisher
{
    // Only the default branch of a private delivery repository can receive a build.
    internal sealed class GitHubDelivery : IDisposable
    {
        const string Workflow = "/actions/workflows/mobile-publisher.yml";
        readonly HttpClient client;
        readonly string endpoint;
        string branch;

#pragma warning disable 0649
        [Serializable] class Repo { public bool @private; public string default_branch; public string full_name; }
        [Serializable] class Result { public long id; public string state, upload_url, digest, html_url; }
#pragma warning restore 0649
        [Serializable] class Draft
        {
            public string tag_name, target_commitish;
            public bool draft = true;
        }
        [Serializable] class Arguments
        {
            public string release, asset, digest, platform, mode, bundle, version, build;
        }
        [Serializable] class Dispatch { public string @ref; public Arguments inputs; }

        public GitHubDelivery(string repo, string token, HttpMessageHandler handler = null)
        {
            if (!ReleasePlan.ValidRepo(repo)) throw new ArgumentException("Use an owner/name repository.");
            endpoint = "https://api.github.com/repos/" + repo;
            client = new HttpClient(handler ?? new HttpClientHandler { AllowAutoRedirect = false });
            client.Timeout = TimeSpan.FromMinutes(30);
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Unity-Mobile-Publisher/0.1.0");
            client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            client.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2026-03-10");
        }

        public void Dispose() => client.Dispose();

        async Task<T> Send<T>(HttpMethod method, string url, string stage, object data = null) where T : class
        {
            using (var request = new HttpRequestMessage(method, url))
            {
                if (data != null) request.Content = data is Stream stream ? new StreamContent(stream) :
                    new StringContent(JsonUtility.ToJson(data), Encoding.UTF8, "application/json");
                if (data is Stream file)
                {
                    request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                    request.Content.Headers.ContentLength = file.Length;
                }
                using (var response = await client.SendAsync(request))
                {
                    if (!response.IsSuccessStatusCode)
                        throw new IOException(stage + " failed (HTTP " + (int)response.StatusCode +
                            "). Check the private repo, workflow and token permissions.");
                    if (method == HttpMethod.Delete) return null;
                    string json = await response.Content.ReadAsStringAsync();
                    return string.IsNullOrWhiteSpace(json) ? null : JsonUtility.FromJson<T>(json);
                }
            }
        }

        public async Task Check(ReleasePlan plan)
        {
            branch = null;
            var repo = await Send<Repo>(HttpMethod.Get, endpoint, "Repository check");
            if (repo == null || !repo.@private || string.IsNullOrEmpty(repo.default_branch) ||
                !string.Equals(repo.full_name, plan.Repository, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Delivery requires a matching private repository. No upload made.");
            var workflow = await Send<Result>(HttpMethod.Get, endpoint + Workflow, "Workflow check");
            if (workflow == null || workflow.state != "active")
                throw new InvalidOperationException("Enable mobile-publisher.yml on the default branch.");
            branch = repo.default_branch;
        }

        public async Task<string> Deliver(ReleasePlan plan, Action<string> status)
        {
            if (!plan.Remote || branch == null)
                throw new InvalidOperationException("Check the delivery repository first.");
            string path = null;
            long id = 0;
            bool dispatching = false;
            try
            {
                status(plan.Target == Platform.IOS ? "Packing Xcode export…" : "Reading Android bundle…");
                path = await Task.Run(() => Transfer.Pack(plan));
                using (var file = File.OpenRead(path))
                {
                    string hash = await Task.Run(() => Transfer.Digest(file));
                    await Check(plan);
                    status("Uploading to a private draft…");
                    string tag = "ump-" + Guid.NewGuid().ToString("N");
                    var release = await Send<Result>(HttpMethod.Post, endpoint + "/releases", "Draft creation",
                        new Draft { tag_name = tag, target_commitish = branch });
                    id = release.id;
                    string url = release.upload_url?.Split('{')[0];
                    if (id <= 0 || !Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
                        uri.Scheme != "https" || uri.Host != "uploads.github.com" || !uri.IsDefaultPort ||
                        !uri.AbsolutePath.EndsWith("/releases/" + id + "/assets", StringComparison.Ordinal))
                        throw new IOException("Unexpected GitHub upload endpoint.");
                    string name = plan.Target == Platform.IOS ? "xcode.tar.gz" : "game.aab";
                    var uploaded = await Send<Result>(HttpMethod.Post, url + "?name=" + name, "Transfer", file);
                    if (uploaded.id <= 0 || uploaded.state != "uploaded" ||
                        (!string.IsNullOrEmpty(uploaded.digest) && uploaded.digest != "sha256:" + hash))
                        throw new IOException("GitHub did not confirm this asset.");
                    status("Starting GitHub Actions…");
                    var args = new Arguments {
                        release = id.ToString(), asset = uploaded.id.ToString(), digest = hash,
                        platform = plan.Key, mode = plan.Mode == Delivery.Upload ? "upload" : "verify",
                        bundle = plan.Identifier, version = plan.Version, build = plan.Build
                    };
                    dispatching = true;
                    var run = await Send<Result>(HttpMethod.Post, endpoint + Workflow + "/dispatches", "Workflow dispatch",
                        new Dispatch { @ref = branch, inputs = args });
                    string page = "https://github.com/" + plan.Repository + "/actions";
                    return run?.html_url != null && run.html_url.StartsWith(page + "/runs/", StringComparison.OrdinalIgnoreCase)
                        ? run.html_url : page;
                }
            }
            catch (Exception e) when (id > 0)
            {
                // A lost dispatch response may still mean a live workflow. Keep its input intact.
                if (!dispatching)
                {
                    try
                    {
                        await Send<Result>(HttpMethod.Delete, endpoint + "/releases/" + id, "Draft cleanup");
                        id = 0;
                    }
                    catch (Exception) { /* Include the draft ID in the recovery message below. */ }
                }
                throw new IOException(e.Message + (id == 0 ? " Draft removed." :
                    " Check Actions and remove private draft #" + id + " if it remains. Do not retry a live upload."));
            }
            finally
            {
                if (plan.Target == Platform.IOS && path != null) File.Delete(path);
            }
        }
    }
}
