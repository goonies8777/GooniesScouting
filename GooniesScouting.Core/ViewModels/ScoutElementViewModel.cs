using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GooniesScouting.Core.Models;

namespace GooniesScouting.Core.ViewModels;

public sealed partial class SelectorOptionViewModel : ObservableObject
{
    private readonly Action<string> _onSelect;

    public string Label { get; }
    public string? PointsSuffix { get; }

    [ObservableProperty]
    private bool _isSelected;

    public IBrush BackgroundBrush => IsSelected
        ? new SolidColorBrush(Color.Parse("#5B2C83"))
        : Brushes.Transparent;

    public IBrush BorderBrush => IsSelected
        ? new SolidColorBrush(Color.Parse("#F5B82E"))
        : Brushes.Transparent;

    public IBrush ForegroundBrush => IsSelected
        ? new SolidColorBrush(Color.Parse("#F8FAFC"))
        : new SolidColorBrush(Color.Parse("#94A3B8"));

    public SelectorOptionViewModel(string label, double? optionPoints, bool isSelected, Action<string> onSelect)
    {
        Label = label;
        PointsSuffix = null;
        _isSelected = isSelected;
        _onSelect = onSelect;
    }

    partial void OnIsSelectedChanged(bool value)
    {
        OnPropertyChanged(nameof(BackgroundBrush));
        OnPropertyChanged(nameof(BorderBrush));
        OnPropertyChanged(nameof(ForegroundBrush));
    }

    [RelayCommand]
    private void Select() => _onSelect(Label);
}

/// <summary>
/// Dynamic control ViewModel bound to an entry inside the active match's Dictionary&lt;string, object?&gt;.
/// </summary>
public sealed partial class ScoutElementViewModel : ObservableObject
{
    private readonly Dictionary<string, object?> _metrics;
    private readonly Action _onMetricChanged;

    public ScoutElementConfig Config { get; }
    public string Id => Config.Id;
    public string Label => Config.Label;
    public string ElementType => Config.Type;
    public string Placeholder => Config.Placeholder ?? "Enter match notes...";
    public int MinValue => Config.Min ?? 0;
    public int MaxValue => Config.Max ?? 99;
    public string PointsHint { get; }
    public bool HasPointsHint => !string.IsNullOrEmpty(PointsHint);

    public IBrush PlusButtonBrush { get; }

    [ObservableProperty]
    private int _intValue;

    [ObservableProperty]
    private bool _boolValue;

    [ObservableProperty]
    private string _selectedOption = string.Empty;

    [ObservableProperty]
    private string _textValue = string.Empty;

    public ObservableCollection<SelectorOptionViewModel> Options { get; } = new();

    public IBrush ToggleCardBackground => BoolValue
        ? new SolidColorBrush(Color.Parse("#2E1447"))
        : new SolidColorBrush(Color.Parse("#222634"));

    public IBrush ToggleCardBorder => BoolValue
        ? new SolidColorBrush(Color.Parse("#F5B82E"))
        : new SolidColorBrush(Color.Parse("#2E3446"));

    public IBrush ToggleTrackBackground => BoolValue
        ? new SolidColorBrush(Color.Parse("#F5B82E"))
        : new SolidColorBrush(Color.Parse("#334155"));

    public string ToggleStateText => BoolValue ? "YES" : "NO";

    public ScoutElementViewModel(
        ScoutElementConfig config,
        Dictionary<string, object?> metrics,
        string alliance,
        Action onMetricChanged)
    {
        Config = config;
        _metrics = metrics;
        _onMetricChanged = onMetricChanged;

        PlusButtonBrush = string.Equals(alliance, "Red", StringComparison.OrdinalIgnoreCase)
            ? new SolidColorBrush(Color.Parse("#DC2626"))
            : string.Equals(alliance, "Blue", StringComparison.OrdinalIgnoreCase)
                ? new SolidColorBrush(Color.Parse("#2563EB"))
                : new SolidColorBrush(Color.Parse("#5B2C83"));

        PointsHint = BuildPointsHint(config);
        InitializeFromMetrics();
    }

    private void InitializeFromMetrics()
    {
        var type = Config.Type.Trim().ToLowerInvariant();
        _metrics.TryGetValue(Config.Id, out var existing);

        switch (type)
        {
            case "counter":
                var initialInt = existing is not null
                    ? Math.Clamp((int)Math.Round(Services.SeasonConfigService.ConvertToDouble(existing)), MinValue, MaxValue)
                    : MinValue;
                IntValue = initialInt;
                _metrics[Config.Id] = initialInt;
                break;

            case "boolean":
                var initialBool = existing is not null && Services.SeasonConfigService.ConvertToBool(existing);
                BoolValue = initialBool;
                _metrics[Config.Id] = initialBool;
                break;

            case "selector":
                var optionList = Config.Options is { Count: > 0 }
                    ? Config.Options
                    : new List<string> { "None", "Low", "Medium", "High" };

                var initialOpt = existing?.ToString();
                if (string.IsNullOrWhiteSpace(initialOpt) || !optionList.Contains(initialOpt, StringComparer.OrdinalIgnoreCase))
                {
                    initialOpt = optionList[0];
                }

                SelectedOption = initialOpt;
                _metrics[Config.Id] = initialOpt;

                foreach (var opt in optionList)
                {
                    double? pts = null;
                    if (Config.OptionPoints is not null && Config.OptionPoints.TryGetValue(opt, out var p))
                    {
                        pts = p;
                    }

                    Options.Add(new SelectorOptionViewModel(
                        opt,
                        pts,
                        string.Equals(opt, initialOpt, StringComparison.OrdinalIgnoreCase),
                        SelectOption));
                }

                break;

            case "text":
                var initialText = existing?.ToString() ?? string.Empty;
                TextValue = initialText;
                _metrics[Config.Id] = initialText;
                break;
        }
    }

    [RelayCommand]
    private void Increment()
    {
        if (IntValue < MaxValue)
        {
            IntValue++;
        }
    }

    [RelayCommand]
    private void Decrement()
    {
        if (IntValue > MinValue)
        {
            IntValue--;
        }
    }

    [RelayCommand]
    private void Toggle()
    {
        BoolValue = !BoolValue;
    }

    private void SelectOption(string option)
    {
        SelectedOption = option;
        foreach (var item in Options)
        {
            item.IsSelected = string.Equals(item.Label, option, StringComparison.OrdinalIgnoreCase);
        }
    }

    partial void OnIntValueChanged(int value)
    {
        _metrics[Config.Id] = value;
        _onMetricChanged();
    }

    partial void OnBoolValueChanged(bool value)
    {
        _metrics[Config.Id] = value;
        OnPropertyChanged(nameof(ToggleCardBackground));
        OnPropertyChanged(nameof(ToggleCardBorder));
        OnPropertyChanged(nameof(ToggleTrackBackground));
        OnPropertyChanged(nameof(ToggleStateText));
        _onMetricChanged();
    }

    partial void OnSelectedOptionChanged(string value)
    {
        _metrics[Config.Id] = value;
        _onMetricChanged();
    }

    partial void OnTextValueChanged(string value)
    {
        _metrics[Config.Id] = value;
        _onMetricChanged();
    }

    private static string BuildPointsHint(ScoutElementConfig cfg) => string.Empty;
}
