namespace OpenDevTools.Avalonia.Inspection.Properties;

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

    public bool WasLocalBinding { get; }

    public bool HadActiveExpression { get; }

    public bool WasTemporarilyOverriddenByLocal { get; }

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
        WasLocalBinding = context.Entry.IsLocalBinding;
        HadActiveExpression = context.Entry.HasActiveExpression;
        WasTemporarilyOverriddenByLocal = context.Entry.IsTemporarilyOverriddenByLocal;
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
        if (WasLocalBinding && !WasTemporarilyOverriddenByLocal)
        {
            if (!Entry.TryRestoreBindingTarget())
            {
                Entry.ClearLocalValuePreservingExpressions();
            }
        }
        else if (OriginalPriority == BindingPriority.Template || (!WasLocalValue && HadActiveExpression))
        {
            Entry.ClearLocalValuePreservingExpressions();
        }
        else if (!WasLocalValue && Entry.CanClearValue)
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
