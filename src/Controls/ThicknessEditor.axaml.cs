using System.Globalization;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using OpenDevTools.Avalonia.Common;

namespace OpenDevTools.Avalonia.Controls;

internal class ThicknessEditor : ContentControl
{
    public static readonly StyledProperty<Thickness> ThicknessProperty =
        AvaloniaProperty.Register<ThicknessEditor, Thickness>(
            nameof(Thickness),
            defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<string?> HeaderProperty =
        AvaloniaProperty.Register<ThicknessEditor, string?>(nameof(Header));

    public static readonly StyledProperty<bool> IsPresentProperty =
        AvaloniaProperty.Register<ThicknessEditor, bool>(nameof(IsPresent), true);

    public static readonly StyledProperty<double> LeftProperty =
        AvaloniaProperty.Register<ThicknessEditor, double>(nameof(Left));

    public static readonly StyledProperty<double> TopProperty =
        AvaloniaProperty.Register<ThicknessEditor, double>(nameof(Top));

    public static readonly StyledProperty<double> RightProperty =
        AvaloniaProperty.Register<ThicknessEditor, double>(nameof(Right));

    public static readonly StyledProperty<double> BottomProperty =
        AvaloniaProperty.Register<ThicknessEditor, double>(nameof(Bottom));

    public static readonly StyledProperty<IBrush?> HighlightProperty =
        AvaloniaProperty.Register<ThicknessEditor, IBrush?>(nameof(Highlight));

    private CompositeDisposable? _templateSubscriptions;
    private bool _isUpdatingThickness;

    public Thickness Thickness
    {
        get => GetValue(ThicknessProperty);
        set => SetValue(ThicknessProperty, value);
    }

    public string? Header
    {
        get => GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    public bool IsPresent
    {
        get => GetValue(IsPresentProperty);
        set => SetValue(IsPresentProperty, value);
    }

    public double Left
    {
        get => GetValue(LeftProperty);
        set => SetValue(LeftProperty, value);
    }

    public double Top
    {
        get => GetValue(TopProperty);
        set => SetValue(TopProperty, value);
    }

    public double Right
    {
        get => GetValue(RightProperty);
        set => SetValue(RightProperty, value);
    }

    public double Bottom
    {
        get => GetValue(BottomProperty);
        set => SetValue(BottomProperty, value);
    }

    public IBrush? Highlight
    {
        get => GetValue(HighlightProperty);
        set => SetValue(HighlightProperty, value);
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);

        _templateSubscriptions?.Dispose();
        _templateSubscriptions = new CompositeDisposable();

        BindSideEditor(e, "PART_Left", LeftProperty);
        BindSideEditor(e, "PART_Top", TopProperty);
        BindSideEditor(e, "PART_Right", RightProperty);
        BindSideEditor(e, "PART_Bottom", BottomProperty);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == ThicknessProperty)
        {
            try
            {
                _isUpdatingThickness = true;
                var value = change.GetNewValue<Thickness>();
                SetCurrentValue(LeftProperty, value.Left);
                SetCurrentValue(TopProperty, value.Top);
                SetCurrentValue(RightProperty, value.Right);
                SetCurrentValue(BottomProperty, value.Bottom);
            }
            finally
            {
                _isUpdatingThickness = false;
            }
        }
        else if (!_isUpdatingThickness &&
                 change.Property.Name is nameof(Left) or nameof(Top) or nameof(Right) or nameof(Bottom))
        {
            SetCurrentValue(ThicknessProperty, new Thickness(Left, Top, Right, Bottom));
        }
    }

    private void BindSideEditor(
        TemplateAppliedEventArgs template,
        string partName,
        StyledProperty<double> property)
    {
        if (template.NameScope.Find<CommitTextBox>(partName) is not { } editor ||
            _templateSubscriptions is null)
        {
            return;
        }

        void OnCommitRequested(object? sender, CommitTextBoxCommitEventArgs args)
        {
            if (double.TryParse(args.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) &&
                double.IsFinite(value))
            {
                DataValidationErrors.ClearErrors(editor);
                SetCurrentValue(property, value);
                editor.CommittedText = value.ToString("0.###", CultureInfo.InvariantCulture);
                return;
            }

            args.IsCancelled = true;
            DataValidationErrors.SetError(editor, new FormatException("Value must be a finite number."));
        }

        editor.CommitRequested += OnCommitRequested;
        _templateSubscriptions.Add(Disposable.Create(() => editor.CommitRequested -= OnCommitRequested));
    }
}