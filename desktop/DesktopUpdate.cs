using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Web.Script.Serialization;

internal static class DesktopUpdate
{
    private const string Repo = "rendalynffseo/agentic-studio";
    private const string Asset = "agenticPower-update.zip";
    private const string VersionFile = "desktop/release-version.txt";
    private const int MaxDownload = 32 * 1024 * 1024;

    internal static void Check(string root)
    {
        try
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var serializer = new JavaScriptSerializer();
            using (var response = Request("https://api.github.com/repos/" + Repo + "/releases/latest"))
            using (var reader = new StreamReader(response.GetResponseStream()))
            {
                var release = serializer.Deserialize<Dictionary<string, object>>(reader.ReadToEnd());
                string tag = (string)release["tag_name"];
                const string prefix = "desktop-";
                long version;
                if (!tag.StartsWith(prefix, StringComparison.Ordinal) ||
                    !Int64.TryParse(tag.Substring(prefix.Length), out version) || version <= InstalledVersion(root))
                    return;

                foreach (Dictionary<string, object> asset in (IEnumerable)release["assets"])
                {
                    if ((string)asset["name"] != Asset)
                        continue;
                    string expectedUrl = "https://github.com/" + Repo + "/releases/download/" + tag + "/" + Asset;
                    long size = Convert.ToInt64(asset["size"]);
                    if ((string)asset["browser_download_url"] != expectedUrl || size < 1 || size > MaxDownload)
                        return;
                    using (var zip = Download(expectedUrl, (int)size, (string)asset["digest"]))
                        Apply(root, zip, version);
                    File.AppendAllText(Path.Combine(root, "desktop", "update.log"),
                        DateTime.UtcNow.ToString("o") + " Installed " + tag + Environment.NewLine);
                    return;
                }
            }
        }
        catch (Exception error)
        {
            try { File.AppendAllText(Path.Combine(root, "desktop", "update.log"),
                DateTime.UtcNow.ToString("o") + " " + error.Message + Environment.NewLine); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    internal static long InstalledVersion(string root)
    {
        string path = Path.Combine(root, VersionFile);
        long version;
        return File.Exists(path) && Int64.TryParse(File.ReadAllText(path), out version) ? version : 0;
    }

    private static HttpWebResponse Request(string url)
    {
        var request = (HttpWebRequest)WebRequest.Create(url);
        request.UserAgent = "agenticPower";
        request.Timeout = 3500;
        request.ReadWriteTimeout = 3500;
        request.MaximumAutomaticRedirections = 5;
        return (HttpWebResponse)request.GetResponse();
    }

    private static MemoryStream Download(string url, int size, string digest)
    {
        var bytes = new byte[size];
        using (var response = Request(url))
        using (var source = response.GetResponseStream())
        {
            int offset = 0;
            while (offset < size)
            {
                int read = source.Read(bytes, offset, size - offset);
                if (read == 0)
                    throw new InvalidDataException("Update download ended early.");
                offset += read;
            }
            if (source.ReadByte() != -1)
                throw new InvalidDataException("Update download exceeded its expected size.");
        }
        using (var sha = SHA256.Create())
        {
            string actual = "sha256:" + BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "");
            if (!String.Equals(actual, digest, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Update download failed its SHA-256 check.");
        }
        return new MemoryStream(bytes, false);
    }

    // force: Setup run by the owner replaces program files whatever build is installed (auto-update never forces).
    internal static void Apply(string root, Stream payload, long version, bool reinstall = false, bool force = false)
    {
        long installed = InstalledVersion(root);
        if (!force && (version < installed || (version == installed && !reinstall)))
            return;

        string staging = Path.Combine(root, ".update-" + Guid.NewGuid().ToString("N"));
        string files = Path.Combine(staging, "files");
        string backup = Path.Combine(staging, "backup");
        Directory.CreateDirectory(files);
        Directory.CreateDirectory(backup);
        var applied = new Stack<string>();
        bool keepBackup = false;
        try
        {
            var paths = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var archive = new ZipArchive(payload, ZipArchiveMode.Read))
            {
                foreach (var file in archive.Entries)
                {
                    string path = file.FullName;
                    if (!Allowed(path) || !seen.Add(path))
                        throw new InvalidDataException("Unexpected file in update: " + path);
                    string target = Path.Combine(files, path);
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    file.ExtractToFile(target);
                    if (path != VersionFile)
                        paths.Add(path);
                }
            }
            if (InstalledVersion(files) != version || !seen.Contains("Agentic Studio.exe") ||
                !seen.Contains("workflow.mjs") || !seen.Contains("desktop/Theme.xaml"))
                throw new InvalidDataException("The update is incomplete or has the wrong release number.");
            paths.Add(VersionFile);
            foreach (string path in paths)
            {
                string target = Path.Combine(root, path);
                string saved = Path.Combine(backup, path);
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                if (File.Exists(target))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(saved));
                    File.Replace(Path.Combine(files, path), target, saved);
                }
                else
                    File.Move(Path.Combine(files, path), target);
                applied.Push(path);
            }
        }
        catch
        {
            keepBackup = true;
            foreach (string path in applied)
            {
                string target = Path.Combine(root, path);
                string saved = Path.Combine(backup, path);
                if (File.Exists(saved))
                    File.Replace(saved, target, null);
                else
                    File.Delete(target);
            }
            keepBackup = false;
            throw;
        }
        finally
        {
            if (!keepBackup)
                Directory.Delete(staging, true);
        }
    }

    private static bool Allowed(string path)
    {
        foreach (string component in path.Split('/'))
            if (component.Length == 0 || component == "." || component == ".." ||
                component.EndsWith(".", StringComparison.Ordinal) ||
                component.EndsWith(" ", StringComparison.Ordinal) ||
                component.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                return false;

        return path.StartsWith("agents/", StringComparison.Ordinal) ||
            path.StartsWith("config/", StringComparison.Ordinal) ||
            path.StartsWith("dashboard/", StringComparison.Ordinal) ||
            path.StartsWith("lib/", StringComparison.Ordinal) ||
            path.StartsWith("templates/", StringComparison.Ordinal) ||
            path.StartsWith("vendor/templates/", StringComparison.Ordinal) ||
            Array.IndexOf(new[] { "scripts/content-agent.mjs", "scripts/desktop-worker.mjs",
                "scripts/template-agent.mjs", "AGENTS.md", "ORCHESTRATOR.md", "README.md",
                "START-HERE.md", "dashboard-server.mjs", "package.json", "workflow.mjs",
                "desktop/Theme.xaml", "desktop/README.md", "desktop/WORKER.md",
                "desktop/agenticPower.ico", "Agentic Studio.exe", VersionFile }, path) >= 0;
    }
}
