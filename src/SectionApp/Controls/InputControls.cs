using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Avalonia.Controls.Primitives;

namespace SectionApp.Controls;

/// <summary>Property row of the inputs column: the name with its unit on the left, the value on the right.</summary>
public class Field : HeaderedContentControl
{
    public static readonly StyledProperty<double> ValueWidthProperty = AvaloniaProperty.Register<Field, double>(nameof(ValueWidth), 108);

    public Field()
    {
        Loaded += (_, _) => ApplyAutomationNames();
        PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty && IsVisible) ApplyAutomationNames(); };
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        ApplyAutomationNames();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if ((change.Property == HeaderProperty || change.Property == ContentProperty)
            && Header is string name && !string.IsNullOrWhiteSpace(name)
            && Content is Control input && input is TextBox or ComboBox or NumericUpDown
            && string.IsNullOrWhiteSpace(AutomationProperties.GetName(input)))
            AutomationProperties.SetName(input, name);
    }

    void ApplyAutomationNames()
    {
        if (Header is not string name || string.IsNullOrWhiteSpace(name)) return;
        var inputs = this.GetVisualDescendants().OfType<Control>()
            .Where(c => c is TextBox or ComboBox or NumericUpDown)
            .Where(c => !c.GetVisualAncestors().TakeWhile(p => p != this).Any(p => p is TextBox or ComboBox or NumericUpDown))
            .ToArray();
        for (int i = 0; i < inputs.Length; i++)
            if (string.IsNullOrWhiteSpace(AutomationProperties.GetName(inputs[i])))
                AutomationProperties.SetName(inputs[i], inputs.Length == 1 ? name : $"{name} ({i + 1} из {inputs.Length})");
    }

    /// <summary>Width of the value column; the rows of one group align on it.</summary>
    public double ValueWidth { get => GetValue(ValueWidthProperty); set => SetValue(ValueWidthProperty, value); }
}

/// <summary>Collapsible group of the inputs column; the header may hold a switch (a check box) of its own.</summary>
public class Group : HeaderedContentControl
{
    public static readonly StyledProperty<bool> IsExpandedProperty = AvaloniaProperty.Register<Group, bool>(nameof(IsExpanded), true,
        defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

    public bool IsExpanded { get => GetValue(IsExpandedProperty); set => SetValue(IsExpandedProperty, value); }

    public static readonly DirectProperty<Group, bool> HasTextHeaderProperty =
        AvaloniaProperty.RegisterDirect<Group, bool>(nameof(HasTextHeader), o => o.HasTextHeader);

    public static readonly DirectProperty<Group, string?> TextHeaderProperty =
        AvaloniaProperty.RegisterDirect<Group, string?>(nameof(TextHeader), o => o.TextHeader);

    bool hasTextHeader;
    string? textHeader;
    public bool HasTextHeader => hasTextHeader;
    public string? TextHeader => textHeader;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == HeaderProperty)
        {
            SetAndRaise(TextHeaderProperty, ref textHeader, Header as string);
            SetAndRaise(HasTextHeaderProperty, ref hasTextHeader, textHeader is not null);
        }
    }
}
