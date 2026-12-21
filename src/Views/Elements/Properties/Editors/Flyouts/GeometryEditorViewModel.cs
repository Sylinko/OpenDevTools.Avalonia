using Avalonia.Media;
using OpenDevTools.Avalonia.Common;
using OpenDevTools.Avalonia.Inspection.Properties;

namespace OpenDevTools.Avalonia.Views.Elements.Properties.Editors.Flyouts;

internal sealed class GeometryEditorViewModel : ObservableObject
{
    public const string CirclePath = "M 50,10 A 40,40 0 1 1 49.99,10 Z";
    public const string RoundedRectPath = "M 16,10 H 84 A 10,10 0 0 1 94,20 V 80 A 10,10 0 0 1 84,90 H 16 A 10,10 0 0 1 6,80 V 20 A 10,10 0 0 1 16,10 Z";
    public const string StarPath = "M 50,5 L 61,38 L 95,38 L 67,58 L 78,92 L 50,71 L 22,92 L 33,58 L 5,38 L 39,38 Z";
    public const string ArrowPath = "M 10,40 H 58 V 20 L 92,50 L 58,80 V 60 H 10 Z";

    public PropertyEditSession Session { get; }

    public Geometry? CurrentGeometry
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public string PathText
    {
        get;
        set => SetProperty(ref field, value);
    } = string.Empty;

    public string ErrorMessage
    {
        get;
        private set
        {
            if (SetProperty(ref field, value))
            {
                RaisePropertyChanged(nameof(HasError));
            }
        }
    } = string.Empty;

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    public bool IsNonPathGeometry
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public string NonPathNotice
    {
        get;
        private set => SetProperty(ref field, value);
    } = string.Empty;

    public RelayCommand<string> ApplyPresetCommand { get; }

    public RelayCommand ApplyPathCommand { get; }

    public RelayCommand ClearCommand { get; }

    public GeometryEditorViewModel(PropertyEditorContext context)
    {
        Session = new PropertyEditSession(context);
        Session.Reverted += (_, _) => LoadFromGeometry(Session.OriginalValue as Geometry);

        ApplyPresetCommand = new RelayCommand<string>(data =>
        {
            if (string.IsNullOrEmpty(data))
            {
                Clear();
                return;
            }

            PathText = data;
            ApplyPath();
        });

        ApplyPathCommand = new RelayCommand(ApplyPath);
        ClearCommand = new RelayCommand(Clear);

        LoadFromGeometry(context.Entry.Value as Geometry);
    }

    public static string FormatSummary(object? value)
    {
        if (value is not Geometry g)
        {
            return "(null)";
        }

        var b = g.Bounds;
        return $"{g.GetType().Name} ({b.Width:0.#}×{b.Height:0.#})";
    }

    public void ApplyPath()
    {
        var trimmed = PathText.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            // Never silently wipe a non-path geometry (e.g. EllipseGeometry/StreamGeometry)
            // when the user hits Apply with an empty text box — use explicit Clear instead.
            ErrorMessage = IsNonPathGeometry
                ? "Enter SVG path data to replace, or click Clear."
                : string.Empty;
            if (!IsNonPathGeometry)
            {
                Clear();
            }

            return;
        }

        try
        {
            var parsed = Geometry.Parse(trimmed);
            var (ok, error) = Session.Commit(parsed);
            if (!ok)
            {
                ErrorMessage = error ?? "Value could not be applied.";
                return;
            }

            ErrorMessage = string.Empty;
            IsNonPathGeometry = false;
            NonPathNotice = string.Empty;
            CurrentGeometry = parsed;
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
    }

    public void Clear()
    {
        ErrorMessage = string.Empty;
        IsNonPathGeometry = false;
        NonPathNotice = string.Empty;
        PathText = string.Empty;
        CurrentGeometry = null;
        Session.Commit(null);
    }

    private void LoadFromGeometry(Geometry? geometry)
    {
        CurrentGeometry = geometry;
        ErrorMessage = string.Empty;

        if (geometry is null)
        {
            PathText = string.Empty;
            IsNonPathGeometry = false;
            NonPathNotice = string.Empty;
            return;
        }

        var raw = geometry.ToString() ?? string.Empty;
        if (raw.StartsWith("Avalonia.Media.", StringComparison.Ordinal))
        {
            PathText = string.Empty;
            IsNonPathGeometry = true;
            NonPathNotice = $"Current value is {geometry.GetType().Name} (no SVG string). Enter path data to replace it, or click Clear.";
        }
        else
        {
            PathText = raw;
            IsNonPathGeometry = false;
            NonPathNotice = string.Empty;
        }
    }
}
