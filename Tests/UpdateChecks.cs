using System.Security.Cryptography;
using System.Text.Json;
using DesktopUpdates;

static class UpdateChecks
{
    public static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("viewer-update-");
        try
        {
            byte[] payload = [1, 2, 3];
            var digest = "sha256:" + Convert.ToHexString(SHA256.HashData(payload));
            object Release(string tag, bool preview = false, bool draft = false, string name = "App.exe") =>
                new { tag_name = tag, prerelease = preview, draft,
                    assets = new[] { new { id = 42, name, digest, size = payload.Length } } };
            int transfers = 0;
            string? Check(string installed, params object[] releases)
            {
                Task<byte[]> Fetch(string url, bool binary)
                {
                    if (!binary) return Task.FromResult(JsonSerializer.SerializeToUtf8Bytes(releases));
                    if (url != "repos/DewiMorgan-org/Example/releases/assets/42") throw new Exception(url);
                    transfers++;
                    return Task.FromResult(payload);
                }
                return ReleaseClient.Download("Example", installed, folder.FullName, Fetch,
                    "Setup.exe", "App.exe").GetAwaiter().GetResult();
            }
            void Reject(object release)
            {
                try { Check("1.0.0", release); }
                catch (InvalidDataException) { return; }
                throw new Exception("Accepted a bad update.");
            }
            var preview = Release("v1.0.0-preview.10", true);
            var stable = Release("v1.0.0");
            if (Check("1.0.0", Release("v1.0.1-preview.2"), Release("v1.0.1", true),
                Release("v2.0.0", draft: true), Release("v1.0.9/../x"), stable) != null || transfers != 0)
                throw new Exception("Unexpected stable update.");
            var path = Check("1.0.0-preview.9", preview, Release("v1.0.0-preview.2", true));
            if (path == null || Check("1.0.0-preview.9", preview) != path || transfers != 1)
                throw new Exception("Preview ordering or cache error.");
            File.WriteAllBytes(path, [4, 5, 6]);
            Check("1.0.0-preview.9", preview);
            if (transfers != 2 || !payload.SequenceEqual(File.ReadAllBytes(path)))
                throw new Exception("Stale cache.");
            if (Check("1.0.0-preview.9", stable, preview) != Path.Combine(folder.FullName, "Example", "v1.0.0", "App.exe"))
                throw new Exception("Missing final release.");
            Reject(Release("v1.0.1", name: "../App.exe"));
            payload[1] = 0;
            Reject(Release("v1.0.1"));
            if (Directory.Exists(Path.Combine(folder.FullName, "Example", "v1.0.1")))
                throw new Exception("Invalid download left behind.");
            Console.WriteLine("Release selection, integrity and cache checks passed.");
        }
        finally { folder.Delete(true); }
    }
}
