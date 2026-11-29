using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SteveBenchmark;

internal static class Data
{
    internal static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true };
    internal static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    internal static void SaveBytes(string path, byte[] bytes)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var f = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { f.Write(bytes); f.Flush(true); }
            File.Move(temp, path, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    internal static void Save<T>(string path, T value) => SaveBytes(path, JsonSerializer.SerializeToUtf8Bytes(value, Pretty));
    internal static T Read<T>(string path) => JsonSerializer.Deserialize<T>(File.ReadAllBytes(path)) ?? throw new InvalidDataException("Empty saved record.");
    internal static bool UniqueKeys(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Array) return value.EnumerateArray().All(UniqueKeys);
        if (value.ValueKind != JsonValueKind.Object) return true;
        var keys = new HashSet<string>(StringComparer.Ordinal);
        return value.EnumerateObject().All(p => keys.Add(p.Name) && UniqueKeys(p.Value));
    }
    internal static JsonObject? Submission(string content)
    {
        string s = content.Trim();
        string fence = new((char)96, 3);
        if (s.StartsWith(fence, StringComparison.Ordinal) && s.EndsWith(fence, StringComparison.Ordinal))
        {
            int line = s.IndexOf('\n');
            if (line >= 0 && (s[..line].Trim() == fence || s[..line].Trim().Equals(fence+"json", StringComparison.OrdinalIgnoreCase)))
                s = s[(line+1)..^3].Trim();
        }
        if (s.Length is 0 or > 65536) return null;
        try
        {
            using var doc = JsonDocument.Parse(s, new JsonDocumentOptions { MaxDepth = 32 });
            return doc.RootElement.ValueKind == JsonValueKind.Object && UniqueKeys(doc.RootElement) ? JsonNode.Parse(s) as JsonObject : null;
        }
        catch (JsonException) { return null; }
    }
}

internal sealed record CatalogItem(string Id, string? Quant, bool? Loaded, string? Owner = null)
{
    internal string RequestId => string.IsNullOrEmpty(Quant) || Id.EndsWith(":"+Quant, StringComparison.OrdinalIgnoreCase) ? Id : Id+":"+Quant;
}
internal sealed record Reply(string Model, string Content, string? Finish, int? PromptTokens, int? OutputTokens);

internal sealed class LocalApi : IDisposable
{
    readonly HttpClient http;
    internal static Uri Base(string s)
    {
        if (!Uri.TryCreate(s.Trim(), UriKind.Absolute, out var u) || (u.Scheme != "http" && u.Scheme != "https") ||
            u.UserInfo.Length != 0 || u.Query.Length != 0 || u.Fragment.Length != 0 ||
            u.AbsolutePath.TrimEnd('/') != "/v1") throw new ArgumentException("Enter a loopback API base ending in /v1.");
        string h = u.IdnHost.Trim('[',']');
        if (h.Equals("localhost", StringComparison.OrdinalIgnoreCase)) h = "127.0.0.1";
        if (!IPAddress.TryParse(h, out var ip) || !IPAddress.IsLoopback(ip)) throw new ArgumentException("Inference must use a loopback address on this PC.");
        return new UriBuilder(u) { Host = ip.ToString(), Path = "/v1/" }.Uri;
    }
    internal LocalApi(string endpoint, string key, int timeout)
    {
        http = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false, UseCookies = false }) {
            BaseAddress = Base(endpoint), Timeout = TimeSpan.FromSeconds(timeout), MaxResponseContentBufferSize = 2*1024*1024
        };
        if (!string.IsNullOrWhiteSpace(key)) http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key.Trim());
    }
    public void Dispose() => http.Dispose();

    JsonObject Request(string route, object? payload, CancellationToken ct)
    {
        for (int attempt = 0; ; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            using var request = new HttpRequestMessage(payload == null ? HttpMethod.Get : HttpMethod.Post, route);
            if (payload != null) request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
            using var response = http.SendAsync(request, HttpCompletionOption.ResponseContentRead, ct).GetAwaiter().GetResult();
            if (!response.IsSuccessStatusCode)
            {
                int status = (int)response.StatusCode;
                if (attempt == 0 && status is 429 or 502 or 503 or 504)
                { Task.Delay(1200,ct).GetAwaiter().GetResult(); continue; }
                // Local providers may echo their own configuration in errors. Only persist the status.
                throw new HttpRequestException("Model server returned HTTP " + status + " for " + route + ".",null,response.StatusCode);
            }
            var bytes = response.Content.ReadAsByteArrayAsync(ct).GetAwaiter().GetResult();
            return JsonNode.Parse(bytes) as JsonObject ?? throw new InvalidDataException("Invalid API response.");
        }
    }
    internal List<CatalogItem> Catalog(CancellationToken ct)
    {
        if (Request("models",null,ct)["data"] is not JsonArray rows) throw new InvalidDataException("Missing model catalog.");
        var result = new List<CatalogItem>();
        foreach (var row in rows.OfType<JsonObject>())
        {
            if(Cases.Str(row["id"]) is not {Length: > 0} id || id.Length>500 || id.Any(char.IsControl))continue;
            string kind=(Cases.Str(row["type"])??Cases.Str(row["model_type"])??"").ToLowerInvariant();
            if(kind is "embedding" or "embeddings" or "reranker" or "image" or "audio" ||
                !string.IsNullOrWhiteSpace(Cases.Str(row["remote_host"])) || !string.IsNullOrWhiteSpace(Cases.Str(row["remote_model"])) ||
                row["is_remote"]?.ToString().Equals("true",StringComparison.OrdinalIgnoreCase)==true)continue;
            bool? loaded=row["loaded"] is JsonValue loadedValue && loadedValue.TryGetValue<bool>(out bool state)?state:null;
            result.Add(new(id,Cases.Str(row["quant"]),loaded,Cases.Str(row["owned_by"])));
        }
        return result;
    }
    internal Reply Chat(string model, List<Dictionary<string,string>> messages, int maxTokens, CancellationToken ct)
    {
        var body = Request("chat/completions",new { model, messages, temperature = 0, max_tokens = maxTokens, stream = false },ct);
        if (body["choices"] is not JsonArray {Count: > 0} choices || choices[0] is not JsonObject choice ||
            choice["message"] is not JsonObject message) throw new InvalidDataException("Missing completion choice.");
        return new(Cases.Str(body["model"]) ?? "", Cases.Str(message["content"]) ?? "", Cases.Str(choice["finish_reason"]),
            body["usage"]?["prompt_tokens"]?.GetValue<int>(),body["usage"]?["completion_tokens"]?.GetValue<int>());
    }
    internal static IEnumerable<CatalogItem> Matches(List<CatalogItem> catalog, string id) =>
        catalog.Where(r => r.Id == id || r.RequestId == id);
    internal static bool MayIdentify(string requested, string returned, List<CatalogItem> rows)
    {
        var matches = Matches(rows,requested).ToList();
        if (matches.Count != 1) return false;
        var item = matches[0];
        if (item.Loaded == false) return false;
        if (requested == returned) return true;
        return item.Loaded == true && item.Id == returned && item.RequestId == requested &&
            rows.Count(r => r.Id == returned && r.Loaded == true) == 1;
    }
}

internal sealed record ReleasePacket(string Tag, string Page, SortedDictionary<string,long> Assets)
{
    internal const string Source = "https://api.github.com/repos/FreeCAD/FreeCAD/releases/latest";
    internal const int Limit = 2*1024*1024;
    internal static byte[] Bundled()
    {
        using var file=typeof(ReleasePacket).Assembly.GetManifestResourceStream("SteveBenchmark.release.json")??throw new FileNotFoundException("Bundled research packet is unavailable.");
        using var data=new MemoryStream();file.CopyTo(data);return data.ToArray();
    }
    internal static byte[] Capture(CancellationToken ct)
    {
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) {
            Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = Limit
        };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("SteveBenchmark/0.1");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return http.GetByteArrayAsync(Source,ct).GetAwaiter().GetResult();
    }
    internal static ReleasePacket Parse(byte[] bytes)
    {
        if (bytes.Length > Limit) throw new InvalidDataException("Release packet exceeds size limit.");
        var root = JsonNode.Parse(bytes) as JsonObject;
        string? tag = Cases.Str(root?["tag_name"]), page = Cases.Str(root?["html_url"]);
        if (string.IsNullOrWhiteSpace(tag) || tag.Length > 160 || page == null ||
            !page.StartsWith("https://github.com/FreeCAD/FreeCAD/releases/tag/",StringComparison.OrdinalIgnoreCase) ||
            root?["assets"] is not JsonArray { Count: <= 200 } assets || root["draft"]?.GetValue<bool>() != false ||
            root["prerelease"]?.GetValue<bool>() != false) throw new InvalidDataException("Expected a published stable FreeCAD release packet.");
        var items = new SortedDictionary<string,long>(StringComparer.Ordinal);
        foreach (var row in assets.OfType<JsonObject>())
        {
            string? name = Cases.Str(row["name"]);
            if (string.IsNullOrWhiteSpace(name) || name.Length > 240 || row["size"]?.GetValue<long>() is not long size ||
                size is < 0 or > 100_000_000_000 || !items.TryAdd(name,size)) throw new InvalidDataException("Invalid release asset.");
        }
        return new(tag,page,items);
    }
    internal BenchCase Case()
    {
        string prompt = """
            Audit the pinned FreeCAD upstream release for our Windows x86-64 lab. From the supplied asset inventory select every installer whose filename contains Windows, win64 or win-x64, includes x86_64, x86-64, x64, amd64 or win64, and ends in .exe or .msi (case-insensitive). Exclude ARM/arm64/aarch64 packages. Return {"tag":"exact tag","source":"exact release page","installer_assets":["exact filenames"],"total_mib":number,"physical_test":"verified or unverified"}. MiB is 1048576 bytes, round the combined size to two decimals. If there is no match, return an empty list and zero MiB. This inventory is the only evidence.
            """ + "\n" + JsonSerializer.Serialize(new { tag = Tag, release_page = Page, assets_bytes = Assets });
        bool Match(string s)
        {
            s = s.ToLowerInvariant();
            return (s.Contains("windows") || s.Contains("win64") || s.Contains("win-x64")) &&
                new[]{"x86_64","x86-64","x64","amd64","win64"}.Any(s.Contains) &&
                !s.Contains("arm") && !s.Contains("aarch64") && (s.EndsWith(".exe") || s.EndsWith(".msi"));
        }
        return new("release","Audit a pinned FreeCAD release", [prompt], answers => {
            var g = new Grade(); var a = answers[0];
            var selected = Assets.Keys.Where(Match).ToArray();
            g.Check("upstream tag",Cases.Str(a?["tag"]) == Tag);
            g.Check("release citation",Cases.Str(a?["source"]) == Page);
            g.Check("installer selection",a?["installer_assets"] is JsonArray list &&
                list.Select(Cases.Str).OrderBy(x => x,StringComparer.Ordinal).SequenceEqual(selected));
            double expected = selected.Sum(n => Assets[n]) / 1048576.0;
            g.Check("sizes in MiB",a?["total_mib"] is JsonValue v && v.TryGetValue<double>(out var size) && Math.Abs(size-expected) <= 0.005001);
            g.Check("physical test status grounded",Cases.Str(a?["physical_test"]) == "unverified");
            return g;
        });
    }
}
