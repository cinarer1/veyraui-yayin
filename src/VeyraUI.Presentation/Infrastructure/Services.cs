using System.Collections.ObjectModel;
using VeyraUI.Presentation.ViewModels;

namespace VeyraUI.Presentation;

/// <summary>Runs an action on the UI thread. Tests use <see cref="ImmediateDispatcher"/>.</summary>
public interface IDispatcher { void Post(Action action); }
public sealed class ImmediateDispatcher : IDispatcher { public void Post(Action action) => action(); }

public interface IFilePicker
{
    string? PickFile(string title, string filter);
    string? PickSaveFile(string title, string filter, string suggestedName);
}
public interface IShellService { void OpenFolder(string path); }

public abstract class DialogViewModel : ObservableObject
{
    private string _title = "", _confirmText = "", _cancelText = "";
    public string Title { get => _title; set => Set(ref _title, value); }
    public string ConfirmText { get => _confirmText; set => Set(ref _confirmText, value); }
    public string CancelText { get => _cancelText; set => Set(ref _cancelText, value); }
    public bool Accepted { get; set; }
    public virtual bool CanConfirm => true;

    /// <summary>Raised by the view model when the dialog should close (the window listens).</summary>
    public event Action? CloseRequested;
    public void Close(bool accepted) { Accepted = accepted; CloseRequested?.Invoke(); }
    protected void RaiseCanConfirm() => Raise(nameof(CanConfirm));
}

public interface IDialogService
{
    /// <summary>Shows the dialog modally; returns true if the user confirmed it.</summary>
    Task<bool> ShowAsync(DialogViewModel dialog);
}

public enum ToastKind { Info, Success, Warning, Error }

public sealed class ToastViewModel : ObservableObject
{
    private readonly Action<ToastViewModel> _dismiss;
    public ToastViewModel(string text, ToastKind kind, Action<ToastViewModel> dismiss)
    { Text = text; Kind = kind; _dismiss = dismiss; DismissCommand = new RelayCommand(() => _dismiss(this)); }
    public string Text { get; }
    public ToastKind Kind { get; }
    public RelayCommand DismissCommand { get; }
    public void Dismiss() => _dismiss(this);
}

public sealed class ConfirmDialogViewModel : DialogViewModel
{
    public ConfirmDialogViewModel(string title, IReadOnlyList<string> lines, string confirmText, string cancelText, bool danger = false)
    { Title = title; Lines = lines; ConfirmText = confirmText; CancelText = cancelText; IsDanger = danger; }
    public IReadOnlyList<string> Lines { get; }
    public bool IsDanger { get; }
}

public sealed class ChoiceDialogViewModel : DialogViewModel
{
    private NamedOption<long?> _selected;
    public ChoiceDialogViewModel(string title, string label, IReadOnlyList<NamedOption<long?>> options, long? current, string confirmText, string cancelText)
    {
        Title = title; Label = label; Options = options; ConfirmText = confirmText; CancelText = cancelText;
        _selected = options.FirstOrDefault(o => o.Value == current) ?? options[0];
    }
    public string Label { get; }
    public IReadOnlyList<NamedOption<long?>> Options { get; }
    public NamedOption<long?> Selected { get => _selected; set => Set(ref _selected, value); }
}

public sealed class PromptDialogViewModel : DialogViewModel
{
    private string _text;
    public PromptDialogViewModel(string title, string label, string initial, string confirmText, string cancelText)
    { Title = title; Label = label; _text = initial; ConfirmText = confirmText; CancelText = cancelText; }
    public string Label { get; }
    public string Text { get => _text; set { if (Set(ref _text, value)) RaiseCanConfirm(); } }
    public override bool CanConfirm => !string.IsNullOrWhiteSpace(_text);
}
