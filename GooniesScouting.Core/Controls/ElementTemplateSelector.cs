using Avalonia.Controls;
using Avalonia.Controls.Templates;
using GooniesScouting.Core.ViewModels;

namespace GooniesScouting.Core.Controls;

/// <summary>
/// Dynamically renders season_config.json elements into touch-friendly Avalonia controls via IDataTemplate.
/// </summary>
public sealed class ElementTemplateSelector : IDataTemplate
{
    public Control? Build(object? param)
    {
        if (param is not ScoutElementViewModel vm)
        {
            return null;
        }

        return vm.ElementType.Trim().ToLowerInvariant() switch
        {
            "counter" => new StepperControl(),
            "boolean" => new ToggleControl(),
            "selector" => new SegmentedSelectorControl(),
            "text" => new NotesTextControl(),
            _ => new NotesTextControl()
        };
    }

    public bool Match(object? data) => data is ScoutElementViewModel;
}
