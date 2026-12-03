using System.IO.Pipes;
using System.IO;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using Windows.Security.Credentials.UI;

namespace HelloAutofillHost;

internal static class Program
{
    [STAThread]
    static int Main()
    {
        try
        {
            using var input = Console.OpenStandardInput();
            using var output = Console.OpenStandardOutput();
            byte[] size = new byte[4]; input.ReadExactly(size);
            int length = BitConverter.ToInt32(size);
            if (length <= 0 || length > 8192) throw new InvalidOperationException("Invalid request size.");
            byte[] data = new byte[length]; input.ReadExactly(data);
            var request = JsonSerializer.Deserialize<Request>(data) ?? throw new InvalidOperationException("Invalid request.");
            if (request.watch == true) { Watch(input, output); return 0; }
            var response = Process(request);
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(response);
            output.Write(BitConverter.GetBytes(bytes.Length)); output.Write(bytes); output.Flush();
            return 0;
        }
        catch (Exception ex)
        {
            try { using var output = Console.OpenStandardOutput(); byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(new Response(null, null, ex.Message)); output.Write(BitConverter.GetBytes(bytes.Length)); output.Write(bytes); output.Flush(); } catch { }
            return 1;
        }
    }
    static void Watch(Stream input, Stream output)
    {
        using var cancellation = new CancellationTokenSource();
        _ = Task.Run(() => { try { while (input.ReadByte() != -1) { } } catch (IOException) { } finally { cancellation.Cancel(); } });
        while (!cancellation.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream("HelloAutofill.ChromeShortcut", PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                pipe.WaitForConnectionAsync(cancellation.Token).GetAwaiter().GetResult();
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(2));
                byte[] command = new byte[1];
                try { if (pipe.ReadAsync(command, timeout.Token).AsTask().GetAwaiter().GetResult() != 1 || command[0] != 1) continue; }
                catch (OperationCanceledException) when (!cancellation.IsCancellationRequested) { continue; }
                byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(new { activate = true });
                output.Write(BitConverter.GetBytes(bytes.Length)); output.Write(bytes); output.Flush();
            }
            catch (OperationCanceledException) { break; }
            catch (IOException) { break; }
        }
    }
    static Response Process(Request request)
    {
        if (request.origin == null || !Uri.TryCreate(request.origin, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https") || uri.AbsolutePath != "/" || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0) throw new InvalidOperationException("Invalid website origin.");
        string origin = uri.GetLeftPart(UriPartial.Authority);
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HelloAutofill", "entries.json");
        var entries = JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(path)) ?? new();
        var matches = entries.Where(e => e.Kind == "website" && string.Equals(e.Origin, origin, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count != 1) throw new InvalidOperationException("No unique website login matches this origin.");
        var entry = matches[0];
        if (!entry.FillUsername && !entry.FillPassword) throw new InvalidOperationException("No fields are enabled for this login.");
        if (request.fieldSelectionVersion != 1 && (!entry.FillUsername || !entry.FillPassword || !entry.AutoSubmit)) throw new InvalidOperationException("Update the Chrome extension to use this login?s field and submission settings.");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var window = new Window { Width = 1, Height = 1, WindowStyle = WindowStyle.None, ShowInTaskbar = false, Opacity = 0, WindowStartupLocation = WindowStartupLocation.CenterScreen };
        Response? response = null;
        window.Loaded += async (_, _) =>
        {
            try
            {
                var available = await UserConsentVerifier.CheckAvailabilityAsync();
                if (available != UserConsentVerifierAvailability.Available) throw new InvalidOperationException($"Windows Hello unavailable: {available}.");
                var result = await UserConsentVerifierInterop.RequestVerificationForWindowAsync(new WindowInteropHelper(window).Handle, $"Verify to fill {entry.Name} on {origin}");
                if (result != UserConsentVerificationResult.Verified) throw new InvalidOperationException($"Verification not completed: {result}.");
                // Re-read settings after verification so a changed or deleted entry cannot be used.
                var current = JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(path)) ?? new();
                var currentEntry = current.SingleOrDefault(e => e.Id == entry.Id && e.Kind == "website" && string.Equals(e.Origin, origin, StringComparison.OrdinalIgnoreCase));
                if (currentEntry == null) throw new InvalidOperationException("The website entry changed during verification.");
                if (!currentEntry.FillUsername && !currentEntry.FillPassword) throw new InvalidOperationException("No fields are enabled for this login.");
                if (request.fieldSelectionVersion != 1 && (!currentEntry.FillUsername || !currentEntry.FillPassword || !currentEntry.AutoSubmit)) throw new InvalidOperationException("Update the Chrome extension to use this login?s field and submission settings.");
                var login = ReadCredential("HelloAutofill/Entry/" + entry.Id.ToString("N"));
                response = new Response(login.Username, login.Password, null, currentEntry.AutoSubmit, currentEntry.FillUsername, currentEntry.FillPassword);
            }
            catch (Exception ex) { response = new Response(null, null, ex.Message); }
            finally { app.Shutdown(); }
        };
        app.Run(window);
        return response ?? throw new InvalidOperationException("Verification did not finish.");
    }
    static Login ReadCredential(string target)
    {
        if (!CredRead(target, 1, 0, out var ptr)) throw new Win32Exception(Marshal.GetLastWin32Error(), "Cannot read saved credential.");
        try
        {
            var c = Marshal.PtrToStructure<CREDENTIAL>(ptr);
            byte[] bytes = new byte[c.CredentialBlobSize];
            try { Marshal.Copy(c.CredentialBlob, bytes, 0, bytes.Length); return JsonSerializer.Deserialize<Login>(bytes) ?? throw new InvalidOperationException("Invalid saved credential."); }
            finally { Array.Clear(bytes); }
        }
        finally { CredFree(ptr); }
    }
    record Request(string? origin, bool? watch, int? fieldSelectionVersion);
    record Response(string? username, string? password, string? error, bool? autoSubmit = null, bool? fillUsername = null, bool? fillPassword = null);
    record Entry(Guid Id, string Name, string? Kind, string? Origin, bool AutoSubmit = true, bool FillUsername = true, bool FillPassword = true);
    record Login(string Username, string Password);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct CREDENTIAL { public uint Flags, Type; public string? TargetName, Comment; public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten; public uint CredentialBlobSize; public IntPtr CredentialBlob; public uint Persist, AttributeCount; public IntPtr Attributes; public string? TargetAlias, UserName; }
    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CredRead(string target, uint type, uint flags, out IntPtr credential);
    [DllImport("advapi32.dll")] static extern void CredFree(IntPtr buffer);
}
