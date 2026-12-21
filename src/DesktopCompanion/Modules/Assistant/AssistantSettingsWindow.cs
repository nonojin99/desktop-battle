using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DesktopCompanion.Core.Assistant;
using DesktopCompanion.Core.Assistant.Llm;
using DesktopCompanion.Core.Assistant.Secrets;
using DesktopCompanion.Core.Config;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfButton = System.Windows.Controls.Button;
using WpfCheckBox = System.Windows.Controls.CheckBox;
using WpfColor = System.Windows.Media.Color;
using WpfComboBox = System.Windows.Controls.ComboBox;
using WpfHorizontalAlignment = System.Windows.HorizontalAlignment;
using WpfOrientation = System.Windows.Controls.Orientation;
using WpfTextBox = System.Windows.Controls.TextBox;

namespace DesktopCompanion.Modules.Assistant;

/// <summary>
/// Normal (activating) dialog for the Stage 4 provider, model, endpoint and API key. The key is typed into a
/// PasswordBox, written straight to the DPAPI secret store, and never shown again or saved in settings.json.
/// "연결 테스트" sends one tiny request with the values currently on screen.
/// </summary>
internal sealed class AssistantSettingsWindow : Window
{
    private static readonly SolidColorBrush Bg = new(WpfColor.FromRgb(28, 31, 38));
    private static readonly SolidColorBrush FieldBg = new(WpfColor.FromRgb(42, 46, 56));
    private static readonly SolidColorBrush FieldBorder = new(WpfColor.FromRgb(78, 88, 108));
    private static readonly SolidColorBrush Muted = new(WpfColor.FromRgb(168, 180, 198));
    private static readonly SolidColorBrush Accent = new(WpfColor.FromRgb(58, 120, 216));

    private readonly AiSettings _settings;
    private readonly ISecretStore _secrets;
    private readonly HttpClient _http;

    private readonly WpfComboBox _provider;
    private readonly WpfTextBox _model;
    private readonly TextBlock _modelHint;
    private readonly WpfTextBox _endpoint;
    private readonly TextBlock _endpointHint;
    private readonly PasswordBox _apiKey;
    private readonly TextBlock _keyStatus;
    private readonly WpfButton _deleteKey;
    private readonly WpfCheckBox _autoAnalyze;
    private readonly TextBlock _status;
    private readonly WpfButton _test;

    private CancellationTokenSource? _testCts;

    public AssistantSettingsWindow(AiSettings settings, ISecretStore secrets, HttpClient http)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _secrets = secrets ?? throw new ArgumentNullException(nameof(secrets));
        _http = http ?? throw new ArgumentNullException(nameof(http));

        Title = "AI 클립보드 비서 설정";
        Width = 460;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;
        ShowInTaskbar = false;
        Background = Bg;
        Foreground = WpfBrushes.White;

        var stack = new StackPanel { Margin = new Thickness(16) };

        stack.Children.Add(Label("AI 공급자"));
        _provider = new WpfComboBox { Height = 28, Margin = new Thickness(0, 0, 0, 10) };
        foreach (string id in LlmProviderIds.All)
        {
            _provider.Items.Add(new ComboBoxItem { Content = LlmProviderIds.DisplayName(id), Tag = id });
        }

        _provider.SelectionChanged += (_, _) => RefreshProviderHints();
        stack.Children.Add(_provider);

        stack.Children.Add(Label("모델 이름"));
        _model = Field(settings.Model);
        stack.Children.Add(_model);
        _modelHint = Hint();
        stack.Children.Add(_modelHint);

        stack.Children.Add(Label("엔드포인트 (비워 두면 기본 주소)"));
        _endpoint = Field(settings.Endpoint);
        stack.Children.Add(_endpoint);
        _endpointHint = Hint();
        stack.Children.Add(_endpointHint);

        stack.Children.Add(Label("API 키 (DPAPI로 이 PC·이 Windows 계정에만 암호화 저장)"));
        _apiKey = new PasswordBox
        {
            Height = 28,
            Padding = new Thickness(6, 3, 6, 3),
            Background = FieldBg,
            Foreground = WpfBrushes.White,
            BorderBrush = FieldBorder,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        stack.Children.Add(_apiKey);

        var keyRow = new DockPanel { Margin = new Thickness(0, 4, 0, 10) };
        _deleteKey = SmallButton("저장된 키 삭제");
        _deleteKey.Click += (_, _) => DeleteStoredKey();
        DockPanel.SetDock(_deleteKey, Dock.Right);
        keyRow.Children.Add(_deleteKey);
        _keyStatus = Hint();
        _keyStatus.Margin = new Thickness(0);
        _keyStatus.VerticalAlignment = VerticalAlignment.Center;
        keyRow.Children.Add(_keyStatus);
        stack.Children.Add(keyRow);

        _autoAnalyze = new WpfCheckBox
        {
            Content = "복사할 때마다 자동으로 말풍선 띄우기 (끄면 Ctrl+Alt+A로만)",
            IsChecked = settings.AutoAnalyzeClipboard,
            Foreground = WpfBrushes.White,
            Margin = new Thickness(0, 0, 0, 6)
        };
        stack.Children.Add(_autoAnalyze);

        var privacy = Hint();
        privacy.Text = "API 키·비밀번호·카드·주민번호처럼 보이는 내용과 비밀번호 관리자에서 복사한 내용은 보내지 않아요.";
        privacy.Margin = new Thickness(0, 0, 0, 12);
        stack.Children.Add(privacy);

        _status = Hint();
        _status.Margin = new Thickness(0, 0, 0, 10);
        stack.Children.Add(_status);

        var buttons = new StackPanel { Orientation = WpfOrientation.Horizontal, HorizontalAlignment = WpfHorizontalAlignment.Right };
        _test = SmallButton("연결 테스트");
        _test.Click += async (_, _) => await RunConnectionTestAsync();
        var save = SmallButton("저장");
        save.Background = Accent;
        save.Click += (_, _) => SaveAndClose();
        var cancel = SmallButton("취소");
        cancel.Click += (_, _) => Close();
        buttons.Children.Add(_test);
        buttons.Children.Add(save);
        buttons.Children.Add(cancel);
        stack.Children.Add(buttons);

        Content = stack;

        string current = LlmProviderIds.Normalize(settings.Provider);
        _provider.SelectedIndex = Math.Max(0, LlmProviderIds.All.ToList().IndexOf(current));
        RefreshProviderHints();

        Closed += (_, _) =>
        {
            _testCts?.Cancel();
            _apiKey.Clear();
        };
    }

    /// <summary>True when the user pressed 저장.</summary>
    public bool Saved { get; private set; }

    private string SelectedProviderId =>
        (_provider.SelectedItem as ComboBoxItem)?.Tag as string ?? LlmProviderIds.None;

    private void RefreshProviderHints()
    {
        string id = SelectedProviderId;
        _modelHint.Text = id switch
        {
            LlmProviderIds.OpenAi => "OpenAI 대시보드의 모델 ID (예: gpt-4o-mini)",
            LlmProviderIds.Anthropic => "Anthropic 콘솔의 모델 ID를 그대로 붙여 넣어 주세요",
            LlmProviderIds.Ollama => "PC에 받아 둔 Ollama 모델 이름 (예: llama3.2)",
            _ => "공급자를 고르면 입력할 수 있어요"
        };
        _endpointHint.Text = id == LlmProviderIds.None
            ? string.Empty
            : $"기본: {LlmEndpoints.DefaultFor(id).AbsoluteUri}  ·  https 또는 localhost만 허용";

        bool enabled = id != LlmProviderIds.None;
        _model.IsEnabled = enabled;
        _endpoint.IsEnabled = enabled;
        _apiKey.IsEnabled = enabled && id != LlmProviderIds.Ollama;
        _test.IsEnabled = enabled;

        bool hasKey = enabled && _secrets.Exists(LlmProviderIds.ApiKeySecretName(id));
        _keyStatus.Text = id == LlmProviderIds.Ollama
            ? "Ollama는 키가 필요 없어요."
            : hasKey ? "저장된 키가 있어요. 바꾸려면 새 키를 입력하세요." : "저장된 키가 없어요.";
        _deleteKey.IsEnabled = hasKey;
    }

    private AiSettings BuildCandidateSettings() => new()
    {
        Provider = SelectedProviderId,
        Model = _model.Text.Trim(),
        Endpoint = _endpoint.Text.Trim(),
        AutoAnalyzeClipboard = _autoAnalyze.IsChecked == true,
        TtsEnabled = _settings.TtsEnabled,
        BubbleAutoHideSeconds = _settings.BubbleAutoHideSeconds,
        ResponseLanguage = _settings.ResponseLanguage,
        MaxInputChars = _settings.MaxInputChars,
        RequestTimeoutSeconds = _settings.RequestTimeoutSeconds
    };

    private async Task RunConnectionTestAsync()
    {
        _testCts?.Cancel();
        var cts = new CancellationTokenSource();
        _testCts = cts;

        AiSettings candidate = BuildCandidateSettings();
        ISecretStore store = _secrets;
        if (_apiKey.Password.Length > 0)
        {
            // Test the typed key without saving it yet.
            var temp = new InMemorySecretStore();
            temp.Set(LlmProviderIds.ApiKeySecretName(candidate.Provider), _apiKey.Password);
            store = temp;
        }

        LlmProviderResolution resolution = new LlmProviderFactory(_http, store).Resolve(candidate);
        if (!resolution.IsReady)
        {
            _status.Text = resolution.Message;
            return;
        }

        _status.Text = "연결 확인 중…";
        _test.IsEnabled = false;
        try
        {
            var request = new LlmRequest(
                "Reply with the single word OK.",
                new[] { new LlmMessage(LlmRole.User, "ping") },
                MaxOutputTokens: 16,
                Temperature: 0.0);
            LlmResult result = await resolution.Provider!.CompleteAsync(request, cts.Token);
            if (cts.IsCancellationRequested)
            {
                return;
            }

            _status.Text = result.Success
                ? $"연결 성공 ({LlmProviderIds.DisplayName(candidate.Provider)} · {candidate.Model})"
                : $"연결 실패{(result.HttpStatus is int code ? $" (HTTP {code})" : string.Empty)}: {ClipboardAssistantEngine.FriendlyError(result)}";
        }
        finally
        {
            _test.IsEnabled = SelectedProviderId != LlmProviderIds.None;
        }
    }

    private void DeleteStoredKey()
    {
        _secrets.Delete(LlmProviderIds.ApiKeySecretName(SelectedProviderId));
        _status.Text = "저장된 키를 삭제했어요.";
        RefreshProviderHints();
    }

    private void SaveAndClose()
    {
        AiSettings candidate = BuildCandidateSettings();
        if (candidate.Endpoint.Length > 0 &&
            (!Uri.TryCreate(candidate.Endpoint, UriKind.Absolute, out Uri? uri) || !LlmEndpoints.IsAllowed(uri)))
        {
            _status.Text = "엔드포인트는 https 주소나 localhost 주소만 쓸 수 있어요.";
            return;
        }

        if (_apiKey.Password.Length > 0 && candidate.Provider != LlmProviderIds.None)
        {
            try
            {
                _secrets.Set(LlmProviderIds.ApiKeySecretName(candidate.Provider), _apiKey.Password.Trim());
            }
            catch (Exception ex)
            {
                _status.Text = $"키를 저장하지 못했어요: {ex.Message}";
                return;
            }
        }

        _settings.Provider = candidate.Provider;
        _settings.Model = candidate.Model;
        _settings.Endpoint = candidate.Endpoint;
        _settings.AutoAnalyzeClipboard = candidate.AutoAnalyzeClipboard;
        Saved = true;
        Close();
    }

    private static TextBlock Label(string text) => new()
    {
        Text = text,
        Foreground = new SolidColorBrush(WpfColor.FromRgb(215, 224, 238)),
        FontSize = 12.5,
        Margin = new Thickness(0, 0, 0, 4)
    };

    private static TextBlock Hint() => new()
    {
        Foreground = Muted,
        FontSize = 11.5,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 3, 0, 10)
    };

    private static WpfTextBox Field(string? text) => new()
    {
        Text = text ?? string.Empty,
        Height = 28,
        Padding = new Thickness(6, 3, 6, 3),
        VerticalContentAlignment = VerticalAlignment.Center,
        Background = FieldBg,
        Foreground = WpfBrushes.White,
        CaretBrush = WpfBrushes.White,
        BorderBrush = FieldBorder
    };

    private static WpfButton SmallButton(string text) => new()
    {
        Content = text,
        MinWidth = 78,
        Height = 28,
        Padding = new Thickness(10, 0, 10, 0),
        Margin = new Thickness(8, 0, 0, 0),
        Background = new SolidColorBrush(WpfColor.FromRgb(52, 58, 72)),
        Foreground = WpfBrushes.White,
        BorderThickness = new Thickness(0),
        Cursor = System.Windows.Input.Cursors.Hand
    };
}
