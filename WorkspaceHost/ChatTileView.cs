using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace WorkspaceHost;

internal sealed class ChatTileView : UserControl, IDisposable
{
    readonly ChatTile settings;
    readonly ComboBox conversations = new() { MinWidth = 40, ToolTip = "Switch conversation" };
    readonly ComboBox providers = new() { MinWidth = 40, ToolTip = "Provider for this conversation" };
    readonly TextBox input = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 36,
        MaxHeight = 110, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, ToolTip = "Ask something… Enter sends; Shift+Enter adds a line." };
    readonly StackPanel messages = new();
    readonly ScrollViewer scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(3) };
    readonly Button send = new() { Content = "Send", Padding = new Thickness(7, 3, 7, 3), ToolTip = "Send message / stop reply" };
    readonly Button menu = new() { Content = "⋯", ToolTip = "Chat settings, new conversation, and providers", Width = 28 };
    CancellationTokenSource? pending;
    bool updating, disposed;
    ChatConversation Current => (ChatConversation)conversations.SelectedItem;
    ChatConnection Connection => (ChatConnection)providers.SelectedItem;

    internal ChatTileView(ChatTile settings)
    {
        this.settings = settings;
        settings.Validate();
        Foreground = Brushes.WhiteSmoke;
        var root = new DockPanel { Margin = new Thickness(6) };
        var top = new Grid { Margin = new Thickness(0, 0, 0, 5) };
        top.ColumnDefinitions.Add(new ColumnDefinition()); top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.Children.Add(conversations); Grid.SetColumn(menu, 1); top.Children.Add(menu);
        DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);
        var bottom = new StackPanel();
        bottom.Children.Add(status);
        var entry = new DockPanel(); DockPanel.SetDock(send, Dock.Right); entry.Children.Add(send); entry.Children.Add(input);
        bottom.Children.Add(entry); DockPanel.SetDock(bottom, Dock.Bottom); root.Children.Add(bottom);
        DockPanel.SetDock(providers, Dock.Top); root.Children.Add(providers);
        scroll.Content = messages; root.Children.Add(scroll); Content = root;
        var options = new ContextMenu();
        void Item(string label, Action action)
        {
            var item = new MenuItem { Header = label };
            item.Click += (_, _) => { try { action(); } catch (Exception error) { status.Text = error.Message; } };
            options.Items.Add(item);
        }
        Item("New chat", NewChat);
        Item("Chat settings…", () => Configure(false));
        Item("Add provider…", () => Configure(true));
        Item("Copy conversation", () => Clipboard.SetText(string.Join("\n\n", Current.Messages.Select(m => $"{m.Role}: {m.Content}"))));
        Item("Delete conversation", () =>
        {
            if (MessageBox.Show(Window.GetWindow(this), "Delete this conversation from this tile? Save your profile to retain the deletion.",
                "Delete conversation", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            settings.Conversations.Remove(Current);
            if (settings.Conversations.Count == 0) NewChat(); else Select(settings.Conversations[0]);
        });
        menu.Click += (_, _) => { options.PlacementTarget = menu; options.IsOpen = true; };
        conversations.SelectionChanged += (_, _) =>
        {
            if (updating || conversations.SelectedItem is not ChatConversation chat) return;
            settings.SelectedId = chat.Id; input.Text = chat.Draft; RefreshProviders(chat); Render();
        };
        providers.SelectionChanged += (_, _) =>
        {
            if (updating || providers.SelectedItem is not ChatConnection provider || conversations.SelectedItem is null) return;
            Current.ConnectionId = provider.Id;
            status.Text = Current.Messages.Count > 0 ? "Future messages send this conversation’s completed history to " + provider.Name + "." : "";
        };
        send.Click += async (_, _) => { if (pending != null) pending.Cancel(); else await SendAsync(); };
        input.TextChanged += (_, _) => { if (!updating && conversations.SelectedItem is ChatConversation chat) chat.Draft = input.Text; };
        input.PreviewKeyDown += async (_, e) =>
        {
            if (e.Key == Key.Enter && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
            { e.Handled = true; if (pending == null) await SendAsync(); }
        };
        if (settings.Conversations.Count == 0) NewChat();
        else Select(settings.Conversations.FirstOrDefault(c => c.Id == settings.SelectedId) ?? settings.Conversations[0]);
    }
    void Select(ChatConversation chat)
    {
        updating = true;
        conversations.ItemsSource = null; conversations.ItemsSource = settings.Conversations;
        conversations.SelectedItem = chat; settings.SelectedId = chat.Id; input.Text = chat.Draft;
        updating = false; RefreshProviders(chat); Render();
    }
    void RefreshProviders(ChatConversation chat)
    {
        updating = true; providers.ItemsSource = null; providers.ItemsSource = settings.Connections;
        providers.SelectedItem = settings.Connections.First(c => c.Id == chat.ConnectionId); updating = false;
    }
    void NewChat()
    {
        var chat = new ChatConversation { ConnectionId = providers.SelectedItem is ChatConnection c ? c.Id : settings.Connections[0].Id };
        settings.Conversations.Add(chat); Select(chat); input.Clear(); status.Text = "";
    }
    TextBox Message(string text) => new() { Text = text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
        BorderThickness = new Thickness(0), Background = Brushes.Transparent, Foreground = Brushes.WhiteSmoke,
        Padding = new Thickness(3), Margin = new Thickness(0, 3, 0, 8) };
    void Render()
    {
        messages.Children.Clear();
        if (Current.Messages.Count == 0)
            messages.Children.Add(new TextBlock { Text = "Ask something…", Opacity = 0.55, Margin = new Thickness(4, 18, 4, 4) });
        foreach (var message in Current.Messages)
        {
            messages.Children.Add(new TextBlock { Text = (message.Role == "user" ? "You" : "Assistant") + (message.Complete ? "" : " · unfinished"), FontSize = 11, Opacity = 0.65 });
            messages.Children.Add(Message(message.Content));
        }
        scroll.ScrollToEnd();
    }
    async Task SendAsync()
    {
        string text = input.Text.Trim();
        if (text.Length == 0 || disposed) return;
        var chat = Current; var connection = Connection;
        string key;
        try
        {
            connection.Validate();
            if (string.IsNullOrWhiteSpace(connection.Model)) throw new InvalidDataException("Open Chat settings and enter a model ID first.");
            key = ChatCredentials.Get(connection);
            if (key.Length == 0 && !new Uri(connection.Endpoint).IsLoopback) throw new InvalidDataException("Open Chat settings and save an API key first.");
        }
        catch (Exception error) { status.Text = error.Message; return; }
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        pending = cancellation;
        var history = chat.Messages.Where(m => m.Complete).ToList();
        history.Add(new ChatMessage { Content = text });
        var user = new ChatMessage { Content = text, Complete = false };
        var reply = new ChatMessage { Role = "assistant", Complete = false };
        chat.Messages.Add(user); chat.Messages.Add(reply);
        if (chat.Title == "New chat") chat.Title = text.Length > 42 ? text[..42] + "…" : text;
        Select(chat); input.Clear(); Render();
        var output = (TextBox)messages.Children[^1];
        conversations.IsEnabled = providers.IsEnabled = menu.IsEnabled = false;
        input.IsEnabled = false; send.Content = "Stop"; status.Text = "Replying…";
        try
        {
            await ChatApi.StreamAsync(connection, key, history, chunk =>
            {
                if (disposed) return;
                reply.Content += chunk; output.AppendText(chunk);
                if (scroll.ScrollableHeight - scroll.VerticalOffset < 80) scroll.ScrollToEnd();
            }, cancellation.Token);
            user.Complete = reply.Complete = true; status.Text = "";
        }
        catch (OperationCanceledException) { if (!disposed) status.Text = "Reply stopped. Unfinished turns are excluded from future requests."; }
        catch (Exception error) { if (!disposed) status.Text = error.Message; }
        finally
        {
            pending = null;
            if (!disposed)
            {
                if (!reply.Complete) input.Text = text;
                conversations.IsEnabled = providers.IsEnabled = menu.IsEnabled = input.IsEnabled = true;
                send.Content = "Send"; Render(); input.Focus();
            }
        }
    }
    void Configure(bool add)
    {
        var old = add ? new ChatConnection { Name = "Custom", Endpoint = "http://localhost:11434/v1/chat/completions" } : Connection;
        var panel = new StackPanel { Margin = new Thickness(16) };
        void Label(string value) => panel.Children.Add(new TextBlock { Text = value, Margin = new Thickness(0, 8, 0, 3), TextWrapping = TextWrapping.Wrap });
        TextBox Field(string label, string value) { Label(label); var box = new TextBox { Text = value }; panel.Children.Add(box); return box; }
        var name = Field("Provider name", old.Name);
        Label("API protocol"); var protocol = new ComboBox { ItemsSource = new[] { "OpenAI", "Claude" }, SelectedItem = old.Protocol }; panel.Children.Add(protocol);
        var endpoint = Field("Full API endpoint URL", old.Endpoint);
        var model = Field("Model ID from your provider", old.Model);
        Label("API key (leave blank to keep the saved key for this endpoint)");
        var password = new PasswordBox(); panel.Children.Add(password);
        var forget = new CheckBox { Content = "Remove saved key", Margin = new Thickness(0, 8, 0, 0) }; panel.Children.Add(forget);
        Label("API usage is billed by your provider. Browser chats are separate. Save your Perch profile to keep conversations and connections; keys stay in Windows Credential Manager.");
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Salmon }; panel.Children.Add(error);
        var save = new Button { Content = "Save", HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0), Padding = new Thickness(18, 5, 18, 5), IsDefault = true }; panel.Children.Add(save);
        var window = new Window { Title = add ? "Add chat provider" : "Chat settings", Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            Width = 460, Height = 550, Owner = Window.GetWindow(this), WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = new SolidColorBrush(Color.FromRgb(20, 30, 44)), Foreground = Brushes.WhiteSmoke };
        protocol.SelectionChanged += (_, _) =>
        {
            if ((string)protocol.SelectedItem == "Claude" && endpoint.Text == "https://api.openai.com/v1/chat/completions") endpoint.Text = "https://api.anthropic.com/v1/messages";
            else if ((string)protocol.SelectedItem == "OpenAI" && endpoint.Text == "https://api.anthropic.com/v1/messages") endpoint.Text = "https://api.openai.com/v1/chat/completions";
        };
        save.Click += (_, _) =>
        {
            try
            {
                var edited = new ChatConnection { Id = old.Id, Name = name.Text.Trim(), Protocol = (string)protocol.SelectedItem, Endpoint = endpoint.Text.Trim(), Model = model.Text.Trim() };
                edited.Validate();
                if (forget.IsChecked == true) ChatCredentials.Set(edited, "");
                else if (password.Password.Length > 0) ChatCredentials.Set(edited, password.Password);
                if (add) settings.Connections.Add(edited);
                else settings.Connections[settings.Connections.IndexOf(old)] = edited;
                Current.ConnectionId = edited.Id; RefreshProviders(Current); status.Text = "Settings saved. Save your Perch profile to retain them.";
                password.Clear(); window.DialogResult = true;
            }
            catch (Exception problem) { error.Text = problem.Message; }
        };
        window.ShowDialog();
    }
    public void Dispose() { disposed = true; pending?.Cancel(); }
}
