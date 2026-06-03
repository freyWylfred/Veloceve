using ClosedXML.Excel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Storage.Pickers;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace Veloceve
{
    /// <summary>
    /// Main window that loads and displays the contents of an xlsx workbook.
    /// </summary>
    public sealed partial class MainWindow : Window
    {
        private XLWorkbook? _workbook;
        private string? _loadedFilePath;
        private ReviewBoardSettings? _lastReviewBoardSettings;
        private int? _lastReviewRequestId;

        public MainWindow()
        {
            InitializeComponent();
            this.Closed += (_, _) =>
            {
                _workbook?.Dispose();
                _workbook = null;
            };
        }

        private async void OpenFileButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var picker = new FileOpenPicker
                {
                    SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                };
                picker.FileTypeFilter.Add(".xlsx");

                // Required for WinUI 3 desktop apps: associate the picker with the window HWND.
                var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
                WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);

                StorageFile? file = await picker.PickSingleFileAsync();
                if (file is null)
                {
                    return;
                }

                FilePathTextBlock.Text = file.Path;
                _loadedFilePath = file.Path;
                PostToReviewBoardButton.IsEnabled = true;
                SuggestReviewBoardButton.IsEnabled = true;
                SetStatus($"Loaded {Path.GetFileName(file.Path)}", StatusKind.Success);
                try
                {
                    await LoadWorkbookAsync(file);
                }
                catch
                {
                    // Roll back the UI state if we could not parse the workbook.
                    PostToReviewBoardButton.IsEnabled = false;
                    SuggestReviewBoardButton.IsEnabled = false;
                    _loadedFilePath = null;
                    FilePathTextBlock.Text = "No file selected.";
                    EmptyStatePanel.Visibility = Visibility.Visible;
                    SetStatus("Failed to load workbook", StatusKind.Error);
                    throw;
                }
            }
            catch (Exception ex)
            {
                await ShowErrorAsync("Failed to open file", ex.Message);
            }
        }

        private async void PostToReviewBoardButton_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(_loadedFilePath) || !File.Exists(_loadedFilePath))
            {
                await ShowErrorAsync("No file loaded", "Open an xlsx file before posting to Review Board.");
                return;
            }

            try
            {
                var defaults = _lastReviewBoardSettings ?? AppConfig.LoadReviewBoardSettings();
                var dialog = new ReviewBoardPostDialog(
                    ((FrameworkElement)Content).XamlRoot,
                    Path.GetFileName(_loadedFilePath),
                    defaults);

                var result = await dialog.ShowAsync();
                if (result != ContentDialogResult.Primary)
                {
                    return;
                }

                var settings = dialog.GetSettings();
                _lastReviewBoardSettings = settings;

                byte[] fileBytes = await File.ReadAllBytesAsync(_loadedFilePath);
                string fileName = Path.GetFileName(_loadedFilePath);

                using var client = new ReviewBoardClient(settings);
                SetStatus("Posting to Review Board...", StatusKind.Info);
                var post = await client.PostFileAttachmentAsync(
                    dialog.Summary,
                    dialog.Description,
                    fileName,
                    fileBytes);

                _lastReviewRequestId = post.ReviewRequestId;
                SetStatus($"Posted review request #{post.ReviewRequestId}", StatusKind.Success);
                await ShowInfoAsync(
                    "Posted to Review Board",
                    $"Review request #{post.ReviewRequestId} was created.\n{post.AbsoluteUrl}");

                await NotifyIfTriggeredAsync(post, dialog.Summary, dialog.Description);
            }
            catch (Exception ex)
            {
                SetStatus("Failed to post to Review Board", StatusKind.Error);
                await ShowErrorAsync("Failed to post to Review Board", ex.Message);
            }
        }

        private async void SuggestReviewBoardButton_Click(object sender, RoutedEventArgs e)
        {
            if (_workbook is null || string.IsNullOrEmpty(_loadedFilePath))
            {
                await ShowErrorAsync("No file loaded", "Open an xlsx file first.");
                return;
            }

            try
            {
                OpenAISettings openAi;
                try
                {
                    openAi = AppConfig.LoadOpenAISettings();
                }
                catch (Exception ex)
                {
                    await ShowErrorAsync("OpenAI configuration error",
                        ex.Message + "\n\nEdit config.ini next to the application and set [openai] ApiKey.");
                    return;
                }

                // Build a snapshot from every worksheet so the model can see the entire issue ticket.
                var snapshotBuilder = new System.Text.StringBuilder();
                foreach (var sheet in _workbook.Worksheets)
                {
                    string snippet = BuildSheetSnapshot(sheet, maxRows: 200, maxColumns: 30);
                    if (string.IsNullOrEmpty(snippet)) continue;

                    snapshotBuilder.Append("# Sheet: ").AppendLine(sheet.Name);
                    snapshotBuilder.AppendLine(snippet);
                    snapshotBuilder.AppendLine();
                }
                string snapshot = snapshotBuilder.ToString();
                if (string.IsNullOrWhiteSpace(snapshot))
                {
                    await ShowErrorAsync("Empty workbook", "The workbook does not contain any data to analyze.");
                    return;
                }

                // Optional template that defines the desired structure of Title / Description / Test.
                ReviewTemplate? template = null;
                if (ReviewTemplateLoader.TryLoad(out var loaded, out string templatePath))
                {
                    if (!loaded.IsEmpty)
                    {
                        template = loaded;
                    }
                }

                string systemPrompt =
                    "You are an assistant that helps software engineers triage defect tickets " +
                    "(Japanese: 障害票) and prepare review requests on Review Board. " +
                    "Given the contents of an xlsx defect ticket, propose a concise Review Board " +
                    "review request. Respond ONLY with a JSON object using this exact schema: " +
                    "{\"summary\": string, \"description\": string, \"test\": string, " +
                    "\"reviewers\": [string], \"focus_points\": [string]}. " +
                    "The 'summary' must be a single line under 100 characters and corresponds to the [Title] section. " +
                    "The 'description' should be Markdown matching the [Description] section structure of the template. " +
                    "The 'test' should be Markdown matching the [Test] section structure of the template, listing concrete test cases. " +
                    "Match the language used in the source data (Japanese if the ticket is in Japanese).";

                var promptBuilder = new System.Text.StringBuilder();
                promptBuilder.AppendLine(
                    "The following data is taken from an xlsx defect ticket (障害票). " +
                    "Please fill in the review request fields by following the template structure exactly.");
                promptBuilder.AppendLine();

                if (template is not null)
                {
                    promptBuilder.AppendLine("=== Review Request Template ===");
                    promptBuilder.AppendLine(template.ToPromptText());
                    promptBuilder.AppendLine("=== End Template ===");
                    promptBuilder.AppendLine();
                }

                promptBuilder.AppendLine("=== Defect Ticket (xlsx snapshot) ===");
                promptBuilder.AppendLine(snapshot);
                promptBuilder.AppendLine("=== End Defect Ticket ===");

                string userPrompt = promptBuilder.ToString();

                var progress = new ContentDialog
                {
                    Title = "Asking OpenAI",
                    Content = new StackPanel
                    {
                        Spacing = 12,
                        Children =
                        {
                            new ProgressRing { IsActive = true, Width = 32, Height = 32 },
                            new TextBlock { Text = "Generating review request suggestion..." },
                        },
                    },
                    XamlRoot = ((FrameworkElement)Content).XamlRoot,
                };

                string raw;
                using (var client = new OpenAIClient(openAi))
                {
                    // Show the progress dialog first so it actually appears before the
                    // request begins, and make sure it is fully dismissed before any
                    // subsequent ContentDialog is shown (WinUI 3 does not allow two
                    // ContentDialogs to be open at the same time).
                    var showTask = progress.ShowAsync().AsTask();
                    try
                    {
                        raw = await client.CompleteChatAsync(userPrompt, systemPrompt, openAi.Model);
                    }
                    finally
                    {
                        try { progress.Hide(); } catch { /* ignore */ }
                        try { await showTask; } catch { /* ignore */ }
                    }
                }

                var suggestion = ParseReviewSuggestion(raw);

                string description = suggestion.Description;
                if (!string.IsNullOrWhiteSpace(suggestion.Test))
                {
                    description += "\n\n## Test\n" + suggestion.Test;
                }
                if (suggestion.FocusPoints.Count > 0)
                {
                    description += "\n\n## Focus points\n" +
                        string.Join("\n", suggestion.FocusPoints.ConvertAll(p => "- " + p));
                }
                if (suggestion.Reviewers.Count > 0)
                {
                    description += "\n\n## Suggested reviewers\n" +
                        string.Join(", ", suggestion.Reviewers);
                }

                var dialog = new ReviewBoardPostDialog(
                    ((FrameworkElement)Content).XamlRoot,
                    string.IsNullOrWhiteSpace(suggestion.Summary)
                        ? Path.GetFileName(_loadedFilePath)
                        : suggestion.Summary,
                    _lastReviewBoardSettings ?? AppConfig.LoadReviewBoardSettings(),
                    description);

                var result = await dialog.ShowAsync();
                if (result != ContentDialogResult.Primary)
                {
                    return;
                }

                var settings = dialog.GetSettings();
                _lastReviewBoardSettings = settings;

                byte[] fileBytes = await File.ReadAllBytesAsync(_loadedFilePath);
                string fileName = Path.GetFileName(_loadedFilePath);

                using var rbClient = new ReviewBoardClient(settings);
                SetStatus("Posting to Review Board...", StatusKind.Info);
                var post = await rbClient.PostFileAttachmentAsync(
                    dialog.Summary,
                    dialog.Description,
                    fileName,
                    fileBytes);

                _lastReviewRequestId = post.ReviewRequestId;
                SetStatus($"Posted review request #{post.ReviewRequestId}", StatusKind.Success);
                await ShowInfoAsync(
                    "Posted to Review Board",
                    $"Review request #{post.ReviewRequestId} was created.\n{post.AbsoluteUrl}");

                await NotifyIfTriggeredAsync(post, dialog.Summary, dialog.Description);
            }
            catch (Exception ex)
            {
                SetStatus("Failed to suggest review request", StatusKind.Error);
                await ShowErrorAsync("Failed to suggest review request", ex.Message);
            }
        }

        private sealed class ReviewSuggestion
        {
            public string Summary { get; set; } = string.Empty;
            public string Description { get; set; } = string.Empty;
            public string Test { get; set; } = string.Empty;
            public List<string> Reviewers { get; set; } = new();
            public List<string> FocusPoints { get; set; } = new();
        }

        private static ReviewSuggestion ParseReviewSuggestion(string raw)
        {
            string json = ExtractJsonObject(raw) ?? raw;
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(json);
                var root = doc.RootElement;
                var suggestion = new ReviewSuggestion
                {
                    Summary = root.TryGetProperty("summary", out var s) ? s.GetString() ?? string.Empty : string.Empty,
                    Description = root.TryGetProperty("description", out var d) ? d.GetString() ?? string.Empty : string.Empty,
                    Test = root.TryGetProperty("test", out var t) ? t.GetString() ?? string.Empty : string.Empty,
                };
                if (root.TryGetProperty("reviewers", out var reviewers) &&
                    reviewers.ValueKind == System.Text.Json.JsonValueKind.Array)
                {
                    foreach (var item in reviewers.EnumerateArray())
                    {
                        string? name = item.GetString();
                        if (!string.IsNullOrWhiteSpace(name)) suggestion.Reviewers.Add(name);
                    }
                }
                if (root.TryGetProperty("focus_points", out var focus) &&
                    focus.ValueKind == System.Text.Json.JsonValueKind.Array)
                {
                    foreach (var item in focus.EnumerateArray())
                    {
                        string? p = item.GetString();
                        if (!string.IsNullOrWhiteSpace(p)) suggestion.FocusPoints.Add(p);
                    }
                }
                return suggestion;
            }
            catch
            {
                // Fall back to using the entire raw text as the description if it is not valid JSON.
                return new ReviewSuggestion
                {
                    Summary = string.Empty,
                    Description = raw,
                };
            }
        }

        private static string? ExtractJsonObject(string text)
        {
            // Strip Markdown code fences such as ```json ... ``` if present.
            int start = text.IndexOf('{');
            int end = text.LastIndexOf('}');
            if (start >= 0 && end > start)
            {
                return text.Substring(start, end - start + 1);
            }
            return null;
        }

        private async void ShipItButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var defaults = _lastReviewBoardSettings ?? AppConfig.LoadReviewBoardSettings();
                var dialog = new ShipItDialog(
                    ((FrameworkElement)Content).XamlRoot,
                    defaults,
                    _lastReviewRequestId);

                var result = await dialog.ShowAsync();
                if (result != ContentDialogResult.Primary)
                {
                    return;
                }

                int? targetId = dialog.ReviewRequestId;
                if (targetId is null)
                {
                    await ShowErrorAsync("Missing review request id", "Enter the review request id to Ship It!.");
                    return;
                }

                var settings = dialog.GetSettings();
                _lastReviewBoardSettings = settings;

                using var client = new ReviewBoardClient(settings);
                SetStatus($"Posting {dialog.Level} Ship It on review request #{targetId}...", StatusKind.Info);
                await client.ShipItAsync(
                    targetId.Value,
                    string.IsNullOrWhiteSpace(dialog.Comment) ? null : dialog.Comment,
                    dialog.Level);

                _lastReviewRequestId = targetId;
                SetStatus($"{dialog.Level} Ship It! posted on #{targetId}", StatusKind.Success);
                await ShowInfoAsync(
                    "Ship It!",
                    $"{dialog.Level} Ship It! review was published on review request #{targetId}.");
            }
            catch (Exception ex)
            {
                SetStatus("Ship It! failed", StatusKind.Error);
                await ShowErrorAsync("Failed to Ship It!", ex.Message);
            }
        }

        private async void AskOpenAIButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                OpenAISettings settings;
                try
                {
                    settings = AppConfig.LoadOpenAISettings();
                }
                catch (Exception ex)
                {
                    await ShowErrorAsync("OpenAI configuration error",
                        ex.Message + "\n\nEdit config.ini next to the application and set [openai] ApiKey.");
                    return;
                }

                string? systemPrompt = null;
                string? initialPrompt = null;

                // If a workbook is loaded, seed the prompt with a snapshot of the active sheet.
                if (_workbook is not null && SheetComboBox.SelectedItem is string sheetName)
                {
                    var sheet = _workbook.Worksheets.FirstOrDefault(s => s.Name == sheetName);
                    if (sheet is not null)
                    {
                        string snapshot = BuildSheetSnapshot(sheet, maxRows: 50, maxColumns: 20);
                        if (!string.IsNullOrEmpty(snapshot))
                        {
                            systemPrompt = "You are a helpful assistant analyzing tabular data from an xlsx worksheet.";
                            initialPrompt =
                                $"The following is a snapshot of worksheet '{sheet.Name}' (TSV).\n" +
                                "Please summarize the data and point out anything notable.\n\n" +
                                snapshot;
                        }
                    }
                }

                using var client = new OpenAIClient(settings);
                var dialog = new OpenAIChatDialog(
                    ((FrameworkElement)Content).XamlRoot,
                    client,
                    settings.Model,
                    systemPrompt,
                    initialPrompt);

                await dialog.ShowAsync();
            }
            catch (Exception ex)
            {
                await ShowErrorAsync("Failed to contact OpenAI", ex.Message);
            }
        }

        private static string BuildSheetSnapshot(IXLWorksheet sheet, int maxRows, int maxColumns)
        {
            var range = sheet.RangeUsed();
            if (range is null) return string.Empty;

            int rowCount = Math.Min(range.RowCount(), maxRows);
            int columnCount = Math.Min(range.ColumnCount(), maxColumns);

            var sb = new System.Text.StringBuilder();
            for (int r = 1; r <= rowCount; r++)
            {
                for (int c = 1; c <= columnCount; c++)
                {
                    if (c > 1) sb.Append('\t');
                    sb.Append(range.Cell(r, c).GetFormattedString());
                }
                sb.Append('\n');
            }
            return sb.ToString();
        }

        private async Task LoadWorkbookAsync(StorageFile file)
        {
            // Dispose any previously loaded workbook.
            _workbook?.Dispose();
            _workbook = null;

            // Read the file into memory so the original file is not locked.
            using var stream = await file.OpenStreamForReadAsync();
            var memory = new MemoryStream();
            await stream.CopyToAsync(memory);
            memory.Position = 0;

            _workbook = new XLWorkbook(memory);

            SheetComboBox.Items.Clear();
            foreach (var sheet in _workbook.Worksheets)
            {
                SheetComboBox.Items.Add(sheet.Name);
            }

            if (SheetComboBox.Items.Count > 0)
            {
                SheetComboBox.SelectedIndex = 0;
            }
            else
            {
                ClearSheetGrid();
            }
        }

        private void SheetComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_workbook is null)
            {
                return;
            }

            if (SheetComboBox.SelectedItem is not string sheetName)
            {
                return;
            }

            var sheet = _workbook.Worksheets.FirstOrDefault(s => s.Name == sheetName);
            if (sheet is null)
            {
                return;
            }

            RenderSheet(sheet);
        }

        private void RenderSheet(IXLWorksheet sheet)
        {
            ClearSheetGrid();

            var range = sheet.RangeUsed();
            if (range is null)
            {
                EmptyStateTextBlock.Text = $"Sheet '{sheet.Name}' has no data.";
                EmptyStatePanel.Visibility = Visibility.Visible;
                return;
            }

            EmptyStatePanel.Visibility = Visibility.Collapsed;

            int rowCount = range.RowCount();
            int columnCount = range.ColumnCount();

            for (int c = 0; c <= columnCount; c++)
            {
                SheetGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            }
            for (int r = 0; r <= rowCount; r++)
            {
                SheetGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }

            var headerBrush = (Brush)Application.Current.Resources["SubtleFillColorSecondaryBrush"];
            var altRowBrush = (Brush)Application.Current.Resources["SubtleFillColorTransparentBrush"];
            var stripeBrush = (Brush)Application.Current.Resources["SubtleFillColorTertiaryBrush"];

            // Column headers (A, B, C, ...).
            for (int c = 1; c <= columnCount; c++)
            {
                var header = CreateCell(GetColumnLetter(c), isHeader: true, headerBrush);
                Grid.SetRow(header, 0);
                Grid.SetColumn(header, c);
                SheetGrid.Children.Add(header);
            }

            // Row headers and cell values.
            for (int r = 1; r <= rowCount; r++)
            {
                Brush? rowBackground = (r % 2 == 0) ? stripeBrush : altRowBrush;

                var rowHeader = CreateCell((range.FirstRow().RowNumber() + r - 1).ToString(), isHeader: true, headerBrush);
                Grid.SetRow(rowHeader, r);
                Grid.SetColumn(rowHeader, 0);
                SheetGrid.Children.Add(rowHeader);

                for (int c = 1; c <= columnCount; c++)
                {
                    var cell = range.Cell(r, c);
                    string text = cell.GetFormattedString();
                    var cellElement = CreateCell(text, isHeader: false, rowBackground);
                    Grid.SetRow(cellElement, r);
                    Grid.SetColumn(cellElement, c);
                    SheetGrid.Children.Add(cellElement);
                }
            }
        }

        private static Border CreateCell(string text, bool isHeader, Brush? background)
        {
            var textBlock = new TextBlock
            {
                Text = text,
                Margin = new Thickness(10, 6, 10, 6),
                TextWrapping = TextWrapping.NoWrap,
                FontSize = 12,
                FontWeight = isHeader ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
                Foreground = (Brush)Application.Current.Resources[
                    isHeader ? "TextFillColorSecondaryBrush" : "TextFillColorPrimaryBrush"],
            };

            return new Border
            {
                BorderBrush = (Brush)Application.Current.Resources["DividerStrokeColorDefaultBrush"],
                BorderThickness = new Thickness(0, 0, 1, 1),
                Background = background,
                Child = textBlock,
                MinWidth = isHeader ? 36 : 72,
            };
        }

        private void ClearSheetGrid()
        {
            SheetGrid.Children.Clear();
            SheetGrid.RowDefinitions.Clear();
            SheetGrid.ColumnDefinitions.Clear();
            EmptyStateTextBlock.Text = "xlsx ファイルを開くとここに内容が表示されます";
            EmptyStatePanel.Visibility = Visibility.Visible;
        }

        private enum StatusKind { Info, Success, Warning, Error }

        private void SetStatus(string message, StatusKind kind = StatusKind.Info)
        {
            StatusTextBlock.Text = message;
            StatusIcon.Glyph = kind switch
            {
                StatusKind.Success => "\uE73E", // CheckMark
                StatusKind.Warning => "\uE7BA", // Warning
                StatusKind.Error => "\uEA39",   // ErrorBadge
                _ => "\uE946",                  // Info
            };

            string brushKey = kind switch
            {
                StatusKind.Success => "SystemFillColorSuccessBrush",
                StatusKind.Warning => "SystemFillColorCautionBrush",
                StatusKind.Error => "SystemFillColorCriticalBrush",
                _ => "TextFillColorSecondaryBrush",
            };
            StatusIcon.Foreground = (Brush)Application.Current.Resources[brushKey];
        }

        private static string GetColumnLetter(int columnIndex)
        {
            // Convert a 1-based column index to its Excel column letters (1 -> A, 27 -> AA).
            string result = string.Empty;
            while (columnIndex > 0)
            {
                int remainder = (columnIndex - 1) % 26;
                result = (char)('A' + remainder) + result;
                columnIndex = (columnIndex - 1) / 26;
            }
            return result;
        }

        private async Task ShowErrorAsync(string title, string message)
        {
            var dialog = new ContentDialog
            {
                Title = title,
                Content = message,
                CloseButtonText = "OK",
                XamlRoot = ((FrameworkElement)Content).XamlRoot,
            };
            await dialog.ShowAsync();
        }

        private async Task ShowInfoAsync(string title, string message)
        {
            var dialog = new ContentDialog
            {
                Title = title,
                Content = message,
                CloseButtonText = "OK",
                XamlRoot = ((FrameworkElement)Content).XamlRoot,
            };
            await dialog.ShowAsync();
        }

        private async Task NotifyIfTriggeredAsync(
            ReviewBoardPostResult post,
            string summary,
            string description)
        {
            NotificationSettings notificationSettings;
            TeamsSettings teamsSettings;
            try
            {
                notificationSettings = AppConfig.LoadNotificationSettings();
                teamsSettings = AppConfig.LoadTeamsSettings();
            }
            catch (Exception ex)
            {
                await ShowErrorAsync("Notification configuration error", ex.Message);
                return;
            }

            string content = (summary ?? string.Empty) + "\n" + (description ?? string.Empty);

            // ----- Email notification -----
            if (notificationSettings.IsEnabled)
            {
                var evaluation = NotificationService.Evaluate(notificationSettings, content);
                if (evaluation.ShouldSend)
                {
                    try
                    {
                        await NotificationService.SendAsync(
                            notificationSettings,
                            evaluation.MatchedKeywords,
                            post.AbsoluteUrl,
                            post.ReviewRequestId,
                            summary ?? string.Empty,
                            description ?? string.Empty);

                        await ShowInfoAsync(
                            "Notification sent",
                            "Trigger keyword(s) detected: " + string.Join(", ", evaluation.MatchedKeywords) +
                            "\nNotification email was sent to: " +
                            string.Join(", ", notificationSettings.Recipients));
                    }
                    catch (Exception ex)
                    {
                        await ShowErrorAsync("Failed to send notification email", ex.Message);
                    }
                }
            }

            // ----- Teams notification (Adaptive Card with @-mentions) -----
            if (teamsSettings.IsEnabled)
            {
                // Use Teams-specific keywords if any, otherwise fall back to the
                // [notification] keywords. If neither is configured, post unconditionally.
                List<string> teamsKeywords = teamsSettings.TriggerKeywords.Count > 0
                    ? teamsSettings.TriggerKeywords
                    : notificationSettings.TriggerKeywords;

                List<string> matchedTeamsKeywords;
                if (teamsKeywords.Count == 0)
                {
                    matchedTeamsKeywords = new List<string>();
                }
                else
                {
                    matchedTeamsKeywords = teamsKeywords
                        .Where(k => !string.IsNullOrEmpty(k) &&
                                    content.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0)
                        .ToList();
                    if (matchedTeamsKeywords.Count == 0)
                    {
                        return;
                    }
                }

                try
                {
                    SetStatus("Posting notification to Teams...", StatusKind.Info);
                    await TeamsNotifier.SendAsync(
                        teamsSettings,
                        matchedTeamsKeywords,
                        post.AbsoluteUrl,
                        post.ReviewRequestId,
                        summary ?? string.Empty,
                        description ?? string.Empty);

                    SetStatus("Notified Teams channel", StatusKind.Success);
                }
                catch (Exception ex)
                {
                    SetStatus("Teams notification failed", StatusKind.Error);
                    await ShowErrorAsync("Failed to notify Teams", ex.Message);
                }
            }
        }
    }
}
