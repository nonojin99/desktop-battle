using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DesktopCompanion.Core.Weather;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfButton = System.Windows.Controls.Button;
using WpfColor = System.Windows.Media.Color;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;
using WpfListBox = System.Windows.Controls.ListBox;
using WpfOrientation = System.Windows.Controls.Orientation;
using WpfTextBox = System.Windows.Controls.TextBox;

namespace DesktopCompanion.Modules.Weather;

/// <summary>
/// Lightweight modal-free/dialog WPF window allowing users to search any global city
/// via Open-Meteo's keyless geocoding API and select its coordinates.
/// </summary>
internal sealed class CitySearchWindow : Window
{
    private readonly OpenMeteoClient _client;
    private readonly WpfTextBox _queryBox;
    private readonly WpfButton _searchButton;
    private readonly WpfListBox _resultsList;
    private readonly TextBlock _statusText;
    private readonly WpfButton _applyButton;
    private readonly List<GeocodingCandidate> _candidates = new();

    private CancellationTokenSource? _searchCts;

    public GeocodingCandidate? SelectedCandidate { get; private set; }

    public CitySearchWindow(OpenMeteoClient client, string initialCity)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));

        Title = "도시 검색 (Open-Meteo)";
        Width = 420;
        Height = 340;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;
        ShowInTaskbar = false;
        Background = new SolidColorBrush(WpfColor.FromRgb(28, 31, 38));
        Foreground = WpfBrushes.White;

        var root = new Grid { Margin = new Thickness(14) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = new TextBlock
        {
            Text = "날씨를 조회할 도시 이름을 입력하세요 (한국어/영문):",
            Foreground = new SolidColorBrush(WpfColor.FromRgb(215, 224, 238)),
            FontSize = 12.5,
            Margin = new Thickness(0, 0, 0, 8)
        };
        Grid.SetRow(header, 0);
        root.Children.Add(header);

        var searchRow = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        searchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        searchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _queryBox = new WpfTextBox
        {
            Text = initialCity ?? string.Empty,
            Height = 28,
            Padding = new Thickness(6, 3, 6, 3),
            VerticalContentAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(WpfColor.FromRgb(42, 46, 56)),
            Foreground = WpfBrushes.White,
            CaretBrush = WpfBrushes.White,
            BorderBrush = new SolidColorBrush(WpfColor.FromRgb(78, 88, 108))
        };
        _queryBox.KeyDown += OnQueryKeyDown;
        Grid.SetColumn(_queryBox, 0);
        searchRow.Children.Add(_queryBox);

        _searchButton = new WpfButton
        {
            Content = "검색",
            Width = 68,
            Height = 28,
            Margin = new Thickness(8, 0, 0, 0),
            Background = new SolidColorBrush(WpfColor.FromRgb(58, 120, 216)),
            Foreground = WpfBrushes.White,
            BorderThickness = new Thickness(0),
            Cursor = System.Windows.Input.Cursors.Hand
        };
        _searchButton.Click += async (_, _) => await RunSearchAsync();
        Grid.SetColumn(_searchButton, 1);
        searchRow.Children.Add(_searchButton);

        Grid.SetRow(searchRow, 1);
        root.Children.Add(searchRow);

        _resultsList = new WpfListBox
        {
            Background = new SolidColorBrush(WpfColor.FromRgb(36, 40, 49)),
            Foreground = WpfBrushes.White,
            BorderBrush = new SolidColorBrush(WpfColor.FromRgb(70, 78, 96)),
            Margin = new Thickness(0, 0, 0, 8)
        };
        _resultsList.SelectionChanged += (_, _) => _applyButton!.IsEnabled = _resultsList.SelectedIndex >= 0;
        _resultsList.MouseDoubleClick += (_, _) => ConfirmSelection();
        Grid.SetRow(_resultsList, 2);
        root.Children.Add(_resultsList);

        _statusText = new TextBlock
        {
            Text = "검색 버튼을 누르거나 Enter 키를 누르세요.",
            Foreground = new SolidColorBrush(WpfColor.FromRgb(168, 180, 198)),
            FontSize = 11.5,
            Margin = new Thickness(0, 0, 0, 10)
        };
        Grid.SetRow(_statusText, 3);
        root.Children.Add(_statusText);

        var buttonPanel = new StackPanel
        {
            Orientation = WpfOrientation.Horizontal,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right
        };

        _applyButton = new WpfButton
        {
            Content = "선택 적용",
            Width = 84,
            Height = 28,
            IsEnabled = false,
            Margin = new Thickness(0, 0, 8, 0),
            Background = new SolidColorBrush(WpfColor.FromRgb(56, 152, 92)),
            Foreground = WpfBrushes.White,
            BorderThickness = new Thickness(0),
            Cursor = System.Windows.Input.Cursors.Hand
        };
        _applyButton.Click += (_, _) => ConfirmSelection();

        var cancelButton = new WpfButton
        {
            Content = "취소",
            Width = 68,
            Height = 28,
            Background = new SolidColorBrush(WpfColor.FromRgb(64, 70, 84)),
            Foreground = WpfBrushes.White,
            BorderThickness = new Thickness(0),
            Cursor = System.Windows.Input.Cursors.Hand
        };
        cancelButton.Click += (_, _) =>
        {
            DialogResult = false;
            Close();
        };

        buttonPanel.Children.Add(_applyButton);
        buttonPanel.Children.Add(cancelButton);
        Grid.SetRow(buttonPanel, 4);
        root.Children.Add(buttonPanel);

        Content = root;
        Loaded += (_, _) =>
        {
            _queryBox.Focus();
            _queryBox.SelectAll();
        };
        Closed += (_, _) => CancelPendingSearch();
    }

    private async void OnQueryKeyDown(object sender, WpfKeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await RunSearchAsync();
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            DialogResult = false;
            Close();
        }
    }

    private async Task RunSearchAsync()
    {
        string query = _queryBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(query))
        {
            _statusText.Text = "도시 이름을 입력해 주세요.";
            return;
        }

        CancelPendingSearch();
        _searchCts = new CancellationTokenSource();
        CancellationToken ct = _searchCts.Token;

        _searchButton.IsEnabled = false;
        _applyButton.IsEnabled = false;
        _resultsList.Items.Clear();
        _candidates.Clear();
        _statusText.Text = $"'{query}' 검색 중...";

        try
        {
            IReadOnlyList<GeocodingCandidate> results = await _client.SearchCityAsync(query, ct);
            if (ct.IsCancellationRequested)
            {
                return;
            }

            if (results.Count == 0)
            {
                _statusText.Text = "일치하는 도시를 찾지 못했습니다. (오프라인이거나 철자를 확인하세요)";
                return;
            }

            for (int i = 0; i < results.Count; i++)
            {
                GeocodingCandidate c = results[i];
                _candidates.Add(c);
                string coords = string.Format(CultureInfo.InvariantCulture, "({0:F2}, {1:F2})", c.Latitude, c.Longitude);
                _resultsList.Items.Add($"{c.DisplayName}  {coords}");
            }

            _resultsList.SelectedIndex = 0;
            _applyButton.IsEnabled = true;
            _statusText.Text = $"{results.Count}개의 도시를 찾았습니다. 항목을 선택하세요.";
        }
        catch (OperationCanceledException)
        {
            // Ignore cancellation on close or re-search.
        }
        finally
        {
            _searchButton.IsEnabled = true;
        }
    }

    private void ConfirmSelection()
    {
        int idx = _resultsList.SelectedIndex;
        if (idx >= 0 && idx < _candidates.Count)
        {
            SelectedCandidate = _candidates[idx];
            DialogResult = true;
            Close();
        }
    }

    private void CancelPendingSearch()
    {
        if (_searchCts is not null)
        {
            try
            {
                _searchCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            _searchCts.Dispose();
            _searchCts = null;
        }
    }
}
