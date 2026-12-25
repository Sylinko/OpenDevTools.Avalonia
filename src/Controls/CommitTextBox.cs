namespace OpenDevTools.Avalonia.Controls;

internal sealed class CommitTextBox : TextBox
{
    public static readonly DirectProperty<CommitTextBox, string?> CommittedTextProperty =
        AvaloniaProperty.RegisterDirect<CommitTextBox, string?>(
            nameof(CommittedText),
            o => o.CommittedText,
            (o, v) => o.CommittedText = v);

    public static readonly StyledProperty<bool> IsNumericStepEnabledProperty =
        AvaloniaProperty.Register<CommitTextBox, bool>(nameof(IsNumericStepEnabled));

    public string? CommittedText
    {
        get;
        set => SetAndRaise(CommittedTextProperty, ref field, value);
    }

    public bool IsNumericStepEnabled
    {
        get => GetValue(IsNumericStepEnabledProperty);
        set => SetValue(IsNumericStepEnabledProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(TextBox);

    private bool IsDirty => !string.Equals(Text ?? string.Empty, CommittedText ?? string.Empty, StringComparison.Ordinal);

    public event EventHandler<CommitTextBoxCommitEventArgs>? CommitRequested;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == CommittedTextProperty)
        {
            Text = CommittedText;
        }
    }

    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);
        SelectAll();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                if (!IsReadOnly)
                {
                    TryCommit();
                }

                SelectAll();
                e.Handled = true;
                return;
            case Key.Escape:
                if (IsDirty || DataValidationErrors.GetHasErrors(this))
                {
                    Cancel();
                    e.Handled = true;
                }

                return;
            case Key.Up or Key.Down when IsNumericStepEnabled && !IsReadOnly:
                var scale = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 10.0 :
                    e.KeyModifiers.HasFlag(KeyModifiers.Alt) ? 0.1 : 1.0;
                if (TryStepNumeric(e.Key == Key.Up ? 1 : -1, scale))
                {
                    e.Handled = true;
                    return;
                }

                break;
        }

        base.OnKeyDown(e);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        if (IsNumericStepEnabled && !IsReadOnly && IsFocused && Math.Abs(e.Delta.Y) > double.Epsilon)
        {
            var direction = e.Delta.Y > 0 ? 1 : -1;
            var scale = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 10.0 :
                e.KeyModifiers.HasFlag(KeyModifiers.Alt) ? 0.1 : 1.0;
            if (TryStepNumeric(direction, scale))
            {
                e.Handled = true;
                return;
            }
        }

        base.OnPointerWheelChanged(e);
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        if (IsReadOnly || !IsDirty)
        {
            return;
        }

        TryCommit();
    }

    private bool TryStepNumeric(int direction, double step)
    {
        if (!double.TryParse(Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var current) ||
            !double.IsFinite(current))
        {
            return false;
        }

        var next = current + direction * step;
        Text = next.ToString("0.###", CultureInfo.InvariantCulture);
        TryCommit();
        SelectAll();
        return true;
    }

    private void Cancel()
    {
        Text = CommittedText;
        DataValidationErrors.ClearErrors(this);
        SelectAll();
    }

    private void TryCommit()
    {
        if (IsReadOnly || !IsDirty)
        {
            return;
        }

        var committedBefore = CommittedText;
        var hasHandler = CommitRequested is not null;
        var args = new CommitTextBoxCommitEventArgs(Text);
        CommitRequested?.Invoke(this, args);

        if (!args.IsCancelled && !DataValidationErrors.GetHasErrors(this))
        {
            if (string.Equals(CommittedText, committedBefore, StringComparison.Ordinal))
            {
                if (hasHandler)
                {
                    Text = CommittedText;
                }
                else
                {
                    CommittedText = Text;
                }
            }
        }
        else
        {
            Text = CommittedText;
        }
    }
}

internal sealed class CommitTextBoxCommitEventArgs(string? text) : EventArgs
{
    public string? Text { get; } = text;

    public bool IsCancelled { get; set; }
}