using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Veloceve
{
    /// <summary>
    /// Modal dialog used to collect Review Board login info, the target review
    /// request id, and an optional Ship It! comment.
    /// </summary>
    internal sealed class ShipItDialog
    {
        private readonly ContentDialog _dialog;
        private readonly TextBox _serverUrlBox;
        private readonly TextBox _usernameBox;
        private readonly PasswordBox _secretBox;
        private readonly CheckBox _useTokenCheck;
        private readonly NumberBox _reviewIdBox;
        private readonly ComboBox _levelComboBox;
        private readonly TextBox _commentBox;

        public ShipItDialog(XamlRoot xamlRoot, ReviewBoardSettings? previous, int? defaultReviewId)
        {
            _serverUrlBox = new TextBox
            {
                Header = "Review Board server URL",
                PlaceholderText = "https://reviews.example.com",
                Text = previous?.ServerUrl ?? string.Empty,
            };
            _usernameBox = new TextBox
            {
                Header = "Username",
                Text = previous?.Username ?? string.Empty,
            };
            _secretBox = new PasswordBox
            {
                Header = "API token or password",
                Password = previous?.Secret ?? string.Empty,
            };
            _useTokenCheck = new CheckBox
            {
                Content = "Secret is an API token",
                IsChecked = previous?.UseApiToken ?? true,
            };
            _reviewIdBox = new NumberBox
            {
                Header = "Review request ID",
                SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
                Minimum = 1,
                Value = defaultReviewId ?? double.NaN,
            };
            _levelComboBox = new ComboBox
            {
                Header = "Ship It level",
                MinWidth = 160,
            };
            _levelComboBox.Items.Add("1R");
            _levelComboBox.Items.Add("2R");
            _levelComboBox.Items.Add("3R");
            _levelComboBox.SelectedIndex = 0;
            _commentBox = new TextBox
            {
                Header = "Comment (optional)",
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                Height = 100,
                PlaceholderText = "LGTM!",
            };

            var connectionHeader = new TextBlock
            {
                Text = "Connection",
                FontSize = 12,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Opacity = 0.7,
            };
            var requestHeader = new TextBlock
            {
                Text = "Ship It target",
                FontSize = 12,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Opacity = 0.7,
                Margin = new Thickness(0, 12, 0, 0),
            };

            var userRow = new Grid { ColumnSpacing = 10 };
            userRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            userRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(_usernameBox, 0);
            Grid.SetColumn(_secretBox, 1);
            userRow.Children.Add(_usernameBox);
            userRow.Children.Add(_secretBox);

            var panel = new StackPanel { Spacing = 10, MinWidth = 480 };
            panel.Children.Add(connectionHeader);
            panel.Children.Add(_serverUrlBox);
            panel.Children.Add(userRow);
            panel.Children.Add(_useTokenCheck);
            panel.Children.Add(requestHeader);
            panel.Children.Add(_reviewIdBox);
            panel.Children.Add(_levelComboBox);
            panel.Children.Add(_commentBox);

            _dialog = new ContentDialog
            {
                Title = "Ship It!",
                PrimaryButtonText = "Ship It!",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = xamlRoot,
                Content = new ScrollViewer
                {
                    Content = panel,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    MaxHeight = 520,
                },
            };

            _dialog.PrimaryButtonClick += (s, args) =>
            {
                // Block submission until the required connection fields are filled.
                if (string.IsNullOrWhiteSpace(_serverUrlBox.Text) ||
                    string.IsNullOrWhiteSpace(_usernameBox.Text) ||
                    string.IsNullOrWhiteSpace(_secretBox.Password) ||
                    ReviewRequestId is null)
                {
                    args.Cancel = true;
                }
            };
        }

        public string Comment => _commentBox.Text ?? string.Empty;

        public string Level => _levelComboBox.SelectedItem as string ?? "1R";

        public int? ReviewRequestId
        {
            get
            {
                double v = _reviewIdBox.Value;
                if (double.IsNaN(v) || v < 1) return null;
                return (int)v;
            }
        }

        public ReviewBoardSettings GetSettings() => new()
        {
            ServerUrl = _serverUrlBox.Text?.Trim() ?? string.Empty,
            Username = _usernameBox.Text?.Trim() ?? string.Empty,
            Secret = _secretBox.Password ?? string.Empty,
            UseApiToken = _useTokenCheck.IsChecked == true,
        };

        public Windows.Foundation.IAsyncOperation<ContentDialogResult> ShowAsync() => _dialog.ShowAsync();
    }
}
