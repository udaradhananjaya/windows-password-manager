using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace HelloAutofill;

// Only updates an existing per-user registration created under HelloAutofill's directory.
static class ChromeHostUpdater
{
    const string RegistryPath = @"Software\Google\Chrome\NativeMessagingHosts\com.helloautofill.host";
    const string ResourceName = "HelloAutofill.NativeHost.exe";
    private static readonly object UpdateLock = new();
    private static string HostRoot => Path.GetFullPath(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HelloAutofill", "ChromeHost"));
    public static string UpdateInstalledHost()
    {
        lock (UpdateLock) return UpdateInstalledHostCore();
    }
    private static string UpdateInstalledHostCore()
    {
        using var source = typeof(ChromeHostUpdater).Assembly.GetManifestResourceStream(ResourceName);
        if (source == null) return "The Chrome host is not bundled in this build.";
        using var key = Registry.CurrentUser.OpenSubKey(RegistryPath);
        if (key?.GetValue(null) is not string manifestPath || string.IsNullOrWhiteSpace(manifestPath)) return "No Chrome host is registered for this Windows account.";
        return UpdateManifest(manifestPath, HostRoot, source, typeof(App).Assembly.GetName().Version ?? new Version(0, 0));
    }
    public static string InstallStoreHost(string extensionId)
    {
        if (!Regex.IsMatch(extensionId, @"\A[a-p]{32}\z")) throw new ArgumentException("Invalid Chrome Web Store extension ID.");
        lock (UpdateLock)
        {
            using var source = typeof(ChromeHostUpdater).Assembly.GetManifestResourceStream(ResourceName)
                ?? throw new InvalidOperationException("This build does not include the Chrome host. Use the standalone release build.");
            using var existingKey = Registry.CurrentUser.OpenSubKey(RegistryPath);
            string? registered = existingKey?.GetValue(null) as string;
            string root = HostRoot;
            Directory.CreateDirectory(root);
            string manifestPath = string.IsNullOrWhiteSpace(registered) ? Path.Combine(root, "manifest.json") : Path.GetFullPath(registered);
            string updateResult = PrepareStoreManifest(manifestPath, root, source, typeof(App).Assembly.GetName().Version ?? new Version(0, 0), extensionId, !string.IsNullOrWhiteSpace(registered));
            using var writable = Registry.CurrentUser.CreateSubKey(RegistryPath, true) ?? throw new InvalidOperationException("Unable to register the Chrome host.");
            writable.SetValue(null, manifestPath, RegistryValueKind.String);
            return updateResult;
        }
    }
    internal static string PrepareStoreManifest(string manifestPath, string root, Stream source, Version version, string extensionId, bool alreadyRegistered)
    {
        if (!Regex.IsMatch(extensionId, @"\A[a-p]{32}\z")) throw new ArgumentException("Invalid Chrome Web Store extension ID.");
        Directory.CreateDirectory(root);
        manifestPath = Path.GetFullPath(manifestPath);
        string rootPrefix = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!manifestPath.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("The existing Chrome host registration is outside the Hello Autofill folder.");
        if (!File.Exists(manifestPath))
        {
            if (alreadyRegistered) throw new InvalidOperationException("The existing Chrome host manifest is missing; repair it before installing.");
            var initial = new JsonObject { ["name"] = "com.helloautofill.host", ["description"] = "Hello Autofill Chrome host", ["type"] = "stdio", ["path"] = Path.Combine(root, "NativeHost.exe"), ["allowed_origins"] = new JsonArray("chrome-extension://" + extensionId + "/") };
            WriteManifest(manifestPath, initial);
        }
        string updateResult = UpdateManifest(manifestPath, root, source, version);
        var manifest = JsonNode.Parse(File.ReadAllText(manifestPath))?.AsObject() ?? throw new InvalidOperationException("Invalid Chrome host manifest.");
        var origins = manifest["allowed_origins"]!.AsArray();
        string origin = "chrome-extension://" + extensionId + "/";
        if (!origins.Any(o => string.Equals((string?)o, origin, StringComparison.Ordinal))) { origins.Add(JsonNode.Parse("\"" + origin + "\"")); WriteManifest(manifestPath, manifest); }
        return updateResult;
    }
    private static void WriteManifest(string path, JsonObject json)
    {
        string temp = Path.Combine(Path.GetDirectoryName(path)!, ".manifest-" + Guid.NewGuid().ToString("N") + ".tmp");
        try { File.WriteAllText(temp, json.ToJsonString(new JsonSerializerOptions { WriteIndented = true, TypeInfoResolver = new DefaultJsonTypeInfoResolver() })); File.Move(temp, path, true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    internal static string UpdateManifest(string manifestPath, string root, Stream source, Version version)
    {
        string rootPath = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string manifest = Path.GetFullPath(manifestPath);
        if (!manifest.StartsWith(rootPath, StringComparison.OrdinalIgnoreCase) || !File.Exists(manifest)) throw new InvalidOperationException("The registered Chrome host is outside the Hello Autofill folder.");
        var json = JsonNode.Parse(File.ReadAllText(manifest))?.AsObject() ?? throw new InvalidOperationException("Invalid Chrome host manifest.");
        if ((string?)json["name"] != "com.helloautofill.host" || (string?)json["type"] != "stdio" || json["allowed_origins"] is not JsonArray origins || origins.Count == 0 || origins.Any(o => !Regex.IsMatch((string?)o ?? "", @"\Achrome-extension://[a-p]{32}/\z"))) throw new InvalidOperationException("The Chrome host manifest is not a valid Hello Autofill registration.");
        string oldPath = (string?)json["path"] ?? throw new InvalidOperationException("Chrome host path is missing.");
        string oldFull = Path.GetFullPath(oldPath);
        if (!oldFull.StartsWith(rootPath, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("The registered Chrome host is outside the Hello Autofill folder.");
        var match = Regex.Match(Path.GetFileName(oldFull), @"\ANativeHost-([0-9]+\.[0-9]+\.[0-9]+(?:\.[0-9]+)?)-[0-9a-f]{64}\.exe\z", RegexOptions.IgnoreCase);
        if (match.Success && Version.TryParse(match.Groups[1].Value, out var installed) && installed > version)
        {
            if (!File.Exists(oldFull)) throw new InvalidOperationException("The registered newer Chrome host is missing.");
            return "A newer Chrome host is already installed.";
        }
        Directory.CreateDirectory(rootPath);
        string temporary = Path.Combine(rootPath, ".host-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None)) source.CopyTo(file);
            string hash; using (var file = File.OpenRead(temporary)) hash = Convert.ToHexString(SHA256.HashData(file)).ToLowerInvariant();
            string target = Path.Combine(rootPath, $"NativeHost-{version}-{hash}.exe");
            if (string.Equals(oldFull, target, StringComparison.OrdinalIgnoreCase) && File.Exists(target))
            {
                using var existing = File.OpenRead(target);
                if (Convert.ToHexString(SHA256.HashData(existing)).ToLowerInvariant() != hash) throw new InvalidOperationException("The installed Chrome host file failed verification.");
                return "Chrome host is up to date.";
            }
            try { File.Move(temporary, target, false); }
            catch (IOException) when (File.Exists(target))
            {
                using var existing = File.OpenRead(target);
                if (Convert.ToHexString(SHA256.HashData(existing)).ToLowerInvariant() != hash) throw new InvalidOperationException("The existing Chrome host file failed verification.");
            }
            json["path"] = target;
            WriteManifest(manifest, json);
            return "Chrome host updated. Restart Chrome to refresh the shortcut connection.";
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
