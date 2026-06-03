using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Veloceve
{
    /// <summary>
    /// Modal dialog used to collect Review Board connection info and review-request metadata.
    /// </summary>
    internal sealed class ReviewBoardPostDialog
    {
        private readonly ContentDialog _dialog;
        private readonly TextBox _serverUrlBox;
        private readonly TextBox _usernameBox;
        private readonly PasswordBox _secretBox;
        private readonly CheckBox _useTokenCheck;
        private readonly TextBox _repositoryBox;
        private readonly TextBox _targetGroupsBox;
        private readonly TextBox _targetPeopleBox;
        private readonly TextBox _summaryBox;
        private readonly TextBox _descriptionBox;

        public ReviewBoardPostDialog(
            XamlRoot xamlRoot,
            string defaultSummary,
            ReviewBoardSettings? previous,
            string? defaultDescription = null)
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
            _repositoryBox = new TextBox
            {
                Header = "Repository (optional)",
                Text = previous?.Repository ?? string.Empty,
            };
            _targetGroupsBox = new TextBox
            {
                Header = "Review groups (optional, comma-separated)",
                PlaceholderText = "backend-team, qa",
                Text = previous is null ? string.Empty : string.Join(", ", previous.TargetGroups),
            };
            _targetPeopleBox = new TextBox
            {
                Header = "Reviewers (optional, comma-separated usernames)",
                PlaceholderText = "alice, bob",
                Text = previous is null ? string.Empty : string.Join(", ", previous.TargetPeople),
            };
            _summaryBox = new TextBox
            {
                Header = "Summary",
                Text = defaultSummary,
            };
            _descriptionBox = new TextBox
            {
                Header = "Description",
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                Height = 160,
                Text = defaultDescription ?? string.Empty,
            };

            var connectionHeader = new TextBlock
            {
                Text = "Connection",
                FontSize = 12,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Opacity = 0.7,
                Margin = new Thickness(0, 4, 0, 0),
            };
            var requestHeader = new TextBlock
            {
                Text = "Review request",
                FontSize = 12,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Opacity = 0.7,
                Margin = new Thickness(0, 12, 0, 0),
            };

            var panel = new StackPanel { Spacing = 10, MinWidth = 480 };
            panel.Children.Add(connectionHeader);
            panel.Children.Add(_serverUrlBox);

            var userRow = new Grid { ColumnSpacing = 10 };
            userRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            userRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(_usernameBox, 0);
            Grid.SetColumn(_secretBox, 1);
            userRow.Children.Add(_usernameBox);
            userRow.Children.Add(_secretBox);
            panel.Children.Add(userRow);

            panel.Children.Add(_useTokenCheck);
            panel.Children.Add(_repositoryBox);
            panel.Children.Add(_targetGroupsBox);
            panel.Children.Add(_targetPeopleBox);
            panel.Children.Add(requestHeader);
            panel.Children.Add(_summaryBox);
            panel.Children.Add(_descriptionBox);

            _dialog = new ContentDialog
            {
                Title = "Post to Review Board",
                PrimaryButtonText = "Post",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = xamlRoot,
                Content = new ScrollViewer
                {
                    Content = panel,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    MaxHeight = 560,
                },
            };
        }

        public string Summary => _summaryBox.Text ?? string.Empty;
        public string Description => _descriptionBox.Text ?? string.Empty;

        public ReviewBoardSettings GetSettings() => new()
        {
            ServerUrl = _serverUrlBox.Text?.Trim() ?? string.Empty,
            Username = _usernameBox.Text?.Trim() ?? string.Empty,
            Secret = _secretBox.Password ?? string.Empty,
            UseApiToken = _useTokenCheck.IsChecked == true,
            Repository = string.IsNullOrWhiteSpace(_repositoryBox.Text) ? null : _repositoryBox.Text.Trim(),
        };

        public Windows.Foundation.IAsyncOperation<ContentDialogResult> ShowAsync() => _dialog.ShowAsync();
    }
}
