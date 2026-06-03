using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Veloceve
{
    /// <summary>
    /// Modal dialog that lets the user send a prompt to OpenAI and view the response.
    /// </summary>
    internal sealed class OpenAIChatDialog
    {
        private readonly ContentDialog _dialog;
        private readonly TextBox _promptBox;
        private readonly TextBox _responseBox;
        private readonly TextBlock _modelLabel;
        private readonly ProgressRing _progress;
        private readonly OpenAIClient _client;
        private readonly string _model;
        private readonly string? _systemPrompt;

        public OpenAIChatDialog(
            XamlRoot xamlRoot,
            OpenAIClient client,
            string model,
            string? systemPrompt = null,
            string? initialPrompt = null)
        {
            _client = client;
            _model = model;
            _systemPrompt = systemPrompt;

            _modelLabel = new TextBlock
            {
                Text = $"Model: {model}",
                Opacity = 0.7,
            };
            _promptBox = new TextBox
            {
                Header = "Prompt",
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                Height = 120,
                Text = initialPrompt ?? string.Empty,
            };
            _responseBox = new TextBox
            {
                Header = "Response",
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                IsReadOnly = true,
                Height = 220,
            };
            _progress = new ProgressRing
            {
                IsActive = false,
                Visibility = Visibility.Collapsed,
                Width = 20,
                Height = 20,
            };

            var panel = new StackPanel { Spacing = 10, MinWidth = 520 };
            panel.Children.Add(_modelLabel);
            panel.Children.Add(_promptBox);
            panel.Children.Add(_progress);
            panel.Children.Add(_responseBox);

            _dialog = new ContentDialog
            {
                Title = "Ask OpenAI",
                PrimaryButtonText = "Send",
                SecondaryButtonText = "Close",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = xamlRoot,
                Content = new ScrollViewer
                {
                    Content = panel,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    MaxHeight = 560,
                },
            };

            // Keep the dialog open after Send so the user can iterate.
            _dialog.PrimaryButtonClick += OnSendClickedAsync;
        }

        public Windows.Foundation.IAsyncOperation<ContentDialogResult> ShowAsync() => _dialog.ShowAsync();

        private async void OnSendClickedAsync(ContentDialog sender, ContentDialogButtonClickEventArgs args)
        {
            string prompt = _promptBox.Text?.Trim() ?? string.Empty;
            if (prompt.Length == 0)
            {
                args.Cancel = true;
                return;
            }

            // Defer closing so we can show progress and update the response inline.
            args.Cancel = true;
            var deferral = args.GetDeferral();

            _progress.IsActive = true;
            _progress.Visibility = Visibility.Visible;
            _responseBox.Text = string.Empty;
            sender.IsPrimaryButtonEnabled = false;

            try
            {
                string reply = await _client.CompleteChatAsync(
                    prompt, _systemPrompt, _model).ConfigureAwait(true);
                _responseBox.Text = reply;
            }
            catch (Exception ex)
            {
                _responseBox.Text = "Error: " + ex.Message;
            }
            finally
            {
                _progress.IsActive = false;
                _progress.Visibility = Visibility.Collapsed;
                sender.IsPrimaryButtonEnabled = true;
                deferral.Complete();
            }
        }
    }
}
