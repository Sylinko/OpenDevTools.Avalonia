using ClassicDiagnostics.Avalonia.Common;

namespace ClassicDiagnostics.Avalonia.Inspection.Properties;

/// <summary>
/// Tracks an interactive edit session for a single property inside a flyout or inline editor,
/// capturing the original value and binding priority so live edits can be cleanly reverted.
/// </summary>
internal sealed class PropertyEditSession : ObservableObject
{
    public PropertyEditorContext Context { get; }

    public PropertyEntry Entry => Context.Entry;

    public object? OriginalValue { get; }

    public BindingPriority? OriginalPriority { get; }

    public bool WasLocalValue { get; }

    public bool HasEdited
    {
        get;
        private set
        {
            if (SetProperty(ref field, value))
            {
                RevertCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public RelayCommand RevertCommand { get; }

    public event EventHandler? Reverted;

    public PropertyEditSession(PropertyEditorContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Context = context;
        OriginalValue = context.Entry.Value;
        OriginalPriority = context.Entry.Priority;
        WasLocalValue = context.Entry.Priority == BindingPriority.LocalValue;
        RevertCommand = new RelayCommand(Revert, () => HasEdited);
    }

    public (bool Success, string? Error) Commit(object? value)
    {
        var result = Context.CommitValue(value);
        if (result.Success)
        {
            HasEdited = true;
        }

        return result;
    }

    public void Revert()
    {
        if (!WasLocalValue && Entry.CanClearValue)
        {
            Entry.ClearValue();
        }
        else
        {
            Context.CommitValue(OriginalValue);
        }

        HasEdited = false;
        Reverted?.Invoke(this, EventArgs.Empty);
    }
}
