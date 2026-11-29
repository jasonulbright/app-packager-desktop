using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using ApplicationPackagerUI.Services;
using ApplicationPackagerUI.ViewModels.Windows;
using Wpf.Ui.Controls;

namespace ApplicationPackagerUI.Views.Windows;

public partial class SetupWindow
{
    public const string UnsavedMessage = "Setup has unsaved changes. Save them before closing?";

    private bool _closeConfirmed;
    private bool _asking;
    private ContentDialog? _prompt;

    public SetupWindowViewModel ViewModel { get; }

    public SetupWindow(SetupWindowViewModel viewModel)
    {
        ViewModel = viewModel;
        DataContext = viewModel;
        InitializeComponent();
        AskUnsaved = ShowUnsavedAsync;

        viewModel.CloseRequested += (_, saved) =>
        {
            // A second request while the question is open changes nothing.
            if (_asking && !saved && !_closeConfirmed) return;
            _closeConfirmed |= saved;
            DialogResult = saved;
            Close();
        };
        Closing += OnClosing;
        PreviewKeyDown += OnPreviewKeyDown;
    }

    /// <summary>The question about unsaved entries: Save, Discard or Cancel. The window asks it in its own dialog.</summary>
    public Func<string, Task<WorkbenchUnsavedAnswer>> AskUnsaved { get; set; }

    /// <summary>
    /// Every way out of the window ends here: Skip, Escape, the close button and Alt+F4. Closing cannot wait for a dialog, so a close with
    /// unsaved entries is cancelled, the question runs, and the window closes again once Save or Discard allowed it.
    /// </summary>
    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_closeConfirmed || !ViewModel.HasUnsavedEntries) return;
        e.Cancel = true;
        if (_asking) return;
        _asking = true;
        Dispatcher.BeginInvoke(async () =>
        {
            try
            {
                switch (await AskUnsaved(UnsavedMessage))
                {
                    case WorkbenchUnsavedAnswer.Save:
                        // Save raises the close request itself. A write that fails throws, and the window stays open.
                        ViewModel.SaveCommand.Execute(null);
                        break;
                    case WorkbenchUnsavedAnswer.Discard:
                        ViewModel.DiscardEntries();
                        _closeConfirmed = true;
                        Close();
                        break;
                    default:
                        ViewModel.KeepEntries();
                        break;
                }
            }
            finally { _asking = false; }
        });
    }

    /// <summary>While the question is open, Escape answers it with Cancel and does not reach Skip behind it.</summary>
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || !_asking) return;
        e.Handled = true;
        _prompt?.Hide();
    }

    private async Task<WorkbenchUnsavedAnswer> ShowUnsavedAsync(string message)
    {
        _prompt = new ContentDialog
        {
            Title = "Unsaved Changes",
            Content = new System.Windows.Controls.TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 420 },
            PrimaryButtonText = "Save",
            SecondaryButtonText = "Discard",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            DialogHostEx = SetupDialogHost
        };
        try
        {
            return await _prompt.ShowAsync(CancellationToken.None) switch
            {
                ContentDialogResult.Primary => WorkbenchUnsavedAnswer.Save,
                ContentDialogResult.Secondary => WorkbenchUnsavedAnswer.Discard,
                _ => WorkbenchUnsavedAnswer.Cancel
            };
        }
        finally { _prompt = null; }
    }
}
