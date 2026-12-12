using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Runtime.InteropServices;
using System.ComponentModel;
using System.Security.Cryptography;

namespace WorkspaceHost;

public sealed class ChatConnection
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "OpenAI";
    public string Protocol { get; set; } = "OpenAI";
    public string Endpoint { get; set; } = "https://api.openai.com/v1/chat/completions";
    public string Model { get; set; } = "";
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Id) || string.IsNullOrWhiteSpace(Name) || Model is null ||
            Protocol is not ("OpenAI" or "Claude") || !Uri.TryCreate(Endpoint, UriKind.Absolute, out var uri) ||
            !(uri.Scheme == "https" || (uri.Scheme == "http" && uri.IsLoopback)) ||
            !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
            throw new InvalidDataException("Use an HTTPS API endpoint (HTTP is allowed for localhost), a name, and a supported protocol.");
    }
    public override string ToString() => Name;
}

public sealed class ChatMessage
{
    public string Role { get; set; } = "user";
    public string Content { get; set; } = "";
    public bool Complete { get; set; } = true;
}
public sealed class ChatConversation
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "New chat";
    public string ConnectionId { get; set; } = "";
    public string Draft { get; set; } = "";
    public List<ChatMessage> Messages { get; set; } = new();
    public override string ToString() => Title;
}
public sealed class ChatTile
{
    public List<ChatConnection> Connections { get; set; } = new()
    {
        new(),
        new() { Name = "Claude", Protocol = "Claude", Endpoint = "https://api.anthropic.com/v1/messages" }
    };
    public List<ChatConversation> Conversations { get; set; } = new();
    public string SelectedId { get; set; } = "";
    public void Validate()
    {
        if (Connections is null || Connections.Count == 0 || Connections.Any(c => c is null) ||
            Connections.Select(c => c.Id).Distinct().Count() != Connections.Count || Conversations is null ||
            Conversations.Any(c => c is null || string.IsNullOrWhiteSpace(c.Id) || string.IsNullOrWhiteSpace(c.Title) ||
                !Connections.Any(p => p.Id == c.ConnectionId) || c.Draft is null || c.Messages is null ||
                c.Messages.Any(m => m is null || m.Role is not ("user" or "assistant") || m.Content is null)) ||
            Conversations.Select(c => c.Id).Distinct().Count() != Conversations.Count ||
            (SelectedId != "" && !Conversations.Any(c => c.Id == SelectedId)))
            throw new InvalidDataException("Invalid chat tile or conversation.");
        foreach (var connection in Connections) connection.Validate();
    }
}

// Keys never enter layout JSON. Endpoint changes use a different credential target.
internal static class ChatCredentials
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Credential
    {
        public uint Flags, Type;
        public string TargetName;
        public string? Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist, AttributeCount;
        public IntPtr Attributes;
        public string? TargetAlias, UserName;
    }
    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool Write(ref Credential credential, uint flags);
    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool Read(string target, uint type, uint flags, out IntPtr credential);
    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool Delete(string target, uint type, uint flags);
    [DllImport("advapi32.dll")] static extern void CredFree(IntPtr credential);
    static string Target(ChatConnection connection) => "Stallworth/Perch/Chat/" + connection.Id + "/" +
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(connection.Endpoint + "|" + connection.Protocol)));
    internal static string Get(ChatConnection connection)
    {
        if (!Read(Target(connection), 1, 0, out var pointer))
        {
            int code = Marshal.GetLastWin32Error();
            if (code == 1168) return "";
            throw new Win32Exception(code);
        }
        try
        {
            var value = Marshal.PtrToStructure<Credential>(pointer);
            return Marshal.PtrToStringUni(value.CredentialBlob, (int)value.CredentialBlobSize / 2) ?? "";
        }
        finally { CredFree(pointer); }
    }
    internal static void Set(ChatConnection connection, string key)
    {
        if (key.Length == 0)
        {
            if (!Delete(Target(connection), 1, 0) && Marshal.GetLastWin32Error() != 1168)
                throw new Win32Exception(Marshal.GetLastWin32Error());
            return;
        }
        if (Encoding.Unicode.GetByteCount(key) > 2560) throw new InvalidDataException("API key is too long.");
        var blob = Marshal.StringToCoTaskMemUni(key);
        try
        {
            var credential = new Credential { TargetName = Target(connection), Type = 1, Persist = 2,
                CredentialBlob = blob, CredentialBlobSize = (uint)Encoding.Unicode.GetByteCount(key), UserName = "Perch" };
            if (!Write(ref credential, 0)) throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        finally { Marshal.ZeroFreeCoTaskMemUnicode(blob); }
    }
}

internal static class ChatApi
{
    // Do not forward a credential through an HTTP redirect to another service.
    static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = Timeout.InfiniteTimeSpan };
    internal static async Task StreamAsync(ChatConnection connection, string key, IEnumerable<ChatMessage> messages,
        Action<string> append, CancellationToken cancellation, HttpClient? client = null)
    {
        connection.Validate();
        if (string.IsNullOrWhiteSpace(connection.Model)) throw new InvalidDataException("Set a model ID in Chat settings first.");
        var history = messages.Where(m => m.Complete).Select(m => new { role = m.Role, content = m.Content }).ToArray();
        object body = connection.Protocol == "Claude"
            ? new { model = connection.Model, messages = history, stream = true, max_tokens = 4096 }
            : new { model = connection.Model, messages = history, stream = true };
        using var request = new HttpRequestMessage(HttpMethod.Post, connection.Endpoint);
        request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        if (connection.Protocol == "Claude")
        {
            if (key.Length > 0) request.Headers.Add("x-api-key", key);
            request.Headers.Add("anthropic-version", "2023-06-01");
        }
        else if (key.Length > 0) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        using var response = await (client ?? Client).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"{connection.Name} returned HTTP {(int)response.StatusCode}. Check the endpoint, model, API key, quota, and provider access.");
        using var stream = await response.Content.ReadAsStreamAsync(cancellation);
        using var reader = new StreamReader(stream);
        var data = new StringBuilder();
        bool terminal = false, receivedText = false;
        void Event()
        {
            string value = data.ToString().Trim(); data.Clear();
            if (value.Length == 0) return;
            if (value == "[DONE]") { terminal = true; return; }
            using var document = JsonDocument.Parse(value);
            var root = document.RootElement;
            if (root.TryGetProperty("error", out _) ||
                (root.TryGetProperty("type", out var errorType) && errorType.GetString() == "error"))
                throw new IOException("The provider reported a streaming error. Check its service status or quota and retry.");
            string? text = null;
            if (connection.Protocol == "Claude")
            {
                string? type = root.TryGetProperty("type", out var t) ? t.GetString() : null;
                if (type == "message_stop") terminal = true;
                if (type == "content_block_delta" && root.TryGetProperty("delta", out var delta) &&
                    delta.TryGetProperty("text", out var content)) text = content.GetString();
            }
            else if (root.TryGetProperty("choices", out var choices) && choices.GetArrayLength() > 0)
            {
                var choice = choices[0];
                if (choice.TryGetProperty("delta", out var delta) && delta.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.String)
                    text = content.GetString();
            }
            if (!string.IsNullOrEmpty(text)) { receivedText = true; append(text); }
        }
        while (await reader.ReadLineAsync(cancellation) is { } line)
        {
            if (line.Length == 0) { Event(); if (terminal) break; }
            else if (line.StartsWith("data:", StringComparison.Ordinal)) data.AppendLine(line[5..].TrimStart());
        }
        if (data.Length > 0 && !terminal) Event();
        if (!terminal) throw new IOException("The connection ended before the reply finished. Retry your message.");
        if (!receivedText) throw new IOException("The provider returned no text. Choose a text chat model or retry.");
    }
}
