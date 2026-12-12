using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WorkspaceHost;
internal static class ChatSelfTest
{
    sealed class Fixture(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => respond(request);
    }
    static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
    static HttpResponseMessage Events(string text, HttpStatusCode code = HttpStatusCode.OK) => new(code) { Content = new StringContent(text, Encoding.UTF8, "text/event-stream") };
    internal static async Task RunAsync()
    {
        var settings = new ChatTile();
        var connection = settings.Connections[0]; connection.Model = "fixture-model";
        var chat = new ChatConversation { ConnectionId = connection.Id, Title = "Project notes",
            Messages = new() { new() { Content = "hello" }, new() { Role = "assistant", Content = "world" } } };
        settings.Conversations.Add(chat); settings.SelectedId = chat.Id;
        var profile = Profile.Classic(); profile.Panels[0].Chats[0] = settings;
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            Profiles.Save(path, profile);
            Require(Profiles.Load(path).Panels[0].Chats[0].Conversations[0].Messages[1].Content == "world", "Chat profile round trip failed.");
            profile.Panels[0].Timers[0] = new TeamTimer();
            try { profile.Validate(); throw new Exception("Overlapping chat accepted."); } catch (InvalidDataException) { }
            profile.Panels[0].Timers.Clear();
            var legacy = JsonSerializer.Deserialize<Profile>("{\"Name\":\"Legacy\",\"Panels\":[{\"Name\":\"Tools\"}]}")!;
            legacy.Validate(); Require(legacy.Panels[0].Chats.Count == 0, "Legacy profile acquired a chat.");
        }
        finally { File.Delete(path); }
        foreach (string protocol in new[] { "OpenAI", "Claude" })
        {
            var provider = new ChatConnection { Protocol = protocol, Model = "fixture-model" };
            string sse = protocol == "OpenAI"
                ? ": keepalive\n\ndata: {\"choices\":[{\"delta\":{\"content\":\"Hello \"}}]}\n\ndata: {\"choices\":[{\"delta\":{\"content\":\"world\"}}]}\n\ndata: [DONE]\n\n"
                : "event: content_block_delta\ndata: {\"type\":\"content_block_delta\",\"delta\":{\"type\":\"text_delta\",\"text\":\"Hello world\"}}\n\nevent: message_stop\ndata: {\"type\":\"message_stop\"}\n\n";
            using var client = new HttpClient(new Fixture(async request =>
            {
                Require(request.Method == HttpMethod.Post, "Wrong method.");
                using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
                Require(body.RootElement.GetProperty("stream").GetBoolean(), "Streaming disabled.");
                Require(body.RootElement.GetProperty("messages").GetArrayLength() == 2, "Unfinished history included.");
                Require(protocol == "Claude" ? request.Headers.Contains("x-api-key") && request.Headers.Contains("anthropic-version") && body.RootElement.GetProperty("max_tokens").GetInt32() == 4096 : request.Headers.Authorization?.Parameter == "fixture-key", "Wrong provider authentication.");
                return Events(sse);
            }));
            var output = new StringBuilder();
            await ChatApi.StreamAsync(provider, "fixture-key", chat.Messages.Concat(new[] { new ChatMessage { Content = "unfinished", Complete = false } }), s => output.Append(s), CancellationToken.None, client);
            Require(output.ToString() == "Hello world", "Provider stream decoding failed.");
        }
        foreach (var response in new[] {
            Events("data: {\"choices\":[{\"delta\":{\"content\":\"partial\"}}]}\n\n"),
            Events("data: {\"error\":{\"message\":\"fixture\"}}\n\n"),
            Events("quota", HttpStatusCode.TooManyRequests), Events("data: [DONE]\n\n") })
        {
            using var client = new HttpClient(new Fixture(_ => Task.FromResult(response)));
            bool failed = false;
            try { await ChatApi.StreamAsync(connection, "", chat.Messages, _ => { }, CancellationToken.None, client); }
            catch (Exception e) when (e is IOException or HttpRequestException) { failed = true; }
            Require(failed, "Failed or incomplete stream was accepted.");
        }
        using (var cancellation = new CancellationTokenSource())
        using (var client = new HttpClient(new Fixture(_ => Task.FromResult(Events("data: {\"choices\":[{\"delta\":{\"content\":\"partial\"}}]}\n\n")))))
        {
            bool cancelled = false;
            try { await ChatApi.StreamAsync(connection, "", chat.Messages, _ => cancellation.Cancel(), cancellation.Token, client); }
            catch (OperationCanceledException) { cancelled = true; }
            Require(cancelled, "Stop failed to cancel the stream.");
        }
        var credential = new ChatConnection();
        try
        {
            ChatCredentials.Set(credential, "perch-self-test-key");
            Require(ChatCredentials.Get(credential) == "perch-self-test-key", "Credential round trip failed.");
            credential.Endpoint = "https://example.com/v1/chat/completions";
            Require(ChatCredentials.Get(credential) == "", "Endpoint change exposed a saved key.");
        }
        finally { credential.Endpoint = "https://api.openai.com/v1/chat/completions"; ChatCredentials.Set(credential, ""); }
        foreach (var size in new[] { (298, 280), (520, 440) })
        {
            using var view = new ChatTileView(settings);
            var window = new Window { Content = view, Width = size.Item1, Height = size.Item2, Background = new SolidColorBrush(Color.FromRgb(20, 30, 44)), ShowInTaskbar = false, Left = -10000, WindowStartupLocation = WindowStartupLocation.Manual };
            try
            {
                window.Show(); window.UpdateLayout();
                var bitmap = new RenderTargetBitmap(size.Item1, size.Item2, 96, 96, PixelFormats.Pbgra32); bitmap.Render(window);
                var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var file = File.Create(Path.Combine(Path.GetTempPath(), $"perch-chat-{size.Item1}.png")); encoder.Save(file);
            }
            finally { window.Close(); }
        }
        var host = new MainWindow(false) { ShowInTaskbar = false, Opacity = 0 };
        try { host.Show(); host.UpdateLayout(); host.RunChatSmokeTest(); }
        finally { host.Close(); }
    }
}
