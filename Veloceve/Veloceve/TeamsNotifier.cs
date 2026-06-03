using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Veloceve
{
    /// <summary>
    /// Posts Adaptive Card messages with @-mentions to a Microsoft Teams
    /// incoming webhook (Power Automate / "Workflows" connector).
    /// </summary>
    public static class TeamsNotifier
    {
        private static readonly HttpClient SharedHttp = new()
        {
            Timeout = TimeSpan.FromSeconds(30),
        };

        public static async Task SendAsync(
            TeamsSettings settings,
            IEnumerable<string> matchedKeywords,
            string reviewRequestUrl,
            int reviewRequestId,
            string summary,
            string description,
            CancellationToken cancellationToken = default)
        {
            if (settings is null) throw new ArgumentNullException(nameof(settings));
            if (!settings.IsEnabled)
            {
                throw new InvalidOperationException("Teams webhook URL is not configured.");
            }

            string payload = BuildAdaptiveCardPayload(
                settings.Mentions,
                matchedKeywords?.ToList() ?? new List<string>(),
                reviewRequestUrl,
                reviewRequestId,
                summary,
                description);

            using var content = new StringContent(payload, Encoding.UTF8, "application/json");
            using var response = await SharedHttp.PostAsync(
                settings.WebhookUrl, content, cancellationToken).ConfigureAwait(false);

            string body = await response.Content
                .ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException(
                    $"Teams webhook error: HTTP {(int)response.StatusCode} {response.ReasonPhrase}. {body}");
            }
        }

        private static string BuildAdaptiveCardPayload(
            List<TeamsMention> mentions,
            List<string> matchedKeywords,
            string reviewRequestUrl,
            int reviewRequestId,
            string summary,
            string description)
        {
            var mentionTextBuilder = new StringBuilder();
            var entities = new List<Dictionary<string, object>>();
            foreach (var mention in mentions)
            {
                if (string.IsNullOrWhiteSpace(mention.Name) || string.IsNullOrWhiteSpace(mention.Id))
                {
                    continue;
                }

                if (mentionTextBuilder.Length > 0) mentionTextBuilder.Append(' ');
                mentionTextBuilder.Append("<at>").Append(mention.Name).Append("</at>");

                entities.Add(new Dictionary<string, object>
                {
                    { "type", "mention" },
                    { "text", $"<at>{mention.Name}</at>" },
                    {
                        "mentioned",
                        new Dictionary<string, object>
                        {
                            { "id", mention.Id },
                            { "name", mention.Name },
                        }
                    },
                });
            }

            string keywordList = matchedKeywords.Count == 0
                ? "(none)"
                : string.Join(", ", matchedKeywords);

            string bodyPreview = Truncate(description, 600);

            var cardBody = new List<object>
            {
                new Dictionary<string, object>
                {
                    { "type", "TextBlock" },
                    { "size", "Large" },
                    { "weight", "Bolder" },
                    { "text", $"Review request #{reviewRequestId}" },
                    { "wrap", true },
                },
                new Dictionary<string, object>
                {
                    { "type", "TextBlock" },
                    { "spacing", "None" },
                    { "isSubtle", true },
                    { "text", $"Trigger keywords: {keywordList}" },
                    { "wrap", true },
                },
            };

            if (mentionTextBuilder.Length > 0)
            {
                cardBody.Add(new Dictionary<string, object>
                {
                    { "type", "TextBlock" },
                    { "text", $"FYI: {mentionTextBuilder}" },
                    { "wrap", true },
                });
            }

            cardBody.Add(new Dictionary<string, object>
            {
                { "type", "FactSet" },
                {
                    "facts",
                    new[]
                    {
                        new Dictionary<string, object> { { "title", "Summary" }, { "value", string.IsNullOrWhiteSpace(summary) ? "(none)" : summary } },
                        new Dictionary<string, object> { { "title", "URL" }, { "value", reviewRequestUrl } },
                    }
                },
            });

            if (!string.IsNullOrWhiteSpace(bodyPreview))
            {
                cardBody.Add(new Dictionary<string, object>
                {
                    { "type", "TextBlock" },
                    { "text", bodyPreview },
                    { "wrap", true },
                });
            }

            var actions = new List<object>();
            if (Uri.IsWellFormedUriString(reviewRequestUrl, UriKind.Absolute))
            {
                actions.Add(new Dictionary<string, object>
                {
                    { "type", "Action.OpenUrl" },
                    { "title", "Open Review Board" },
                    { "url", reviewRequestUrl },
                });
            }

            var msteams = new Dictionary<string, object>();
            if (entities.Count > 0)
            {
                msteams["entities"] = entities;
            }

            var adaptiveCard = new Dictionary<string, object>
            {
                { "type", "AdaptiveCard" },
                { "$schema", "http://adaptivecards.io/schemas/adaptive-card.json" },
                { "version", "1.4" },
                { "body", cardBody },
            };
            if (actions.Count > 0)
            {
                adaptiveCard["actions"] = actions;
            }
            if (msteams.Count > 0)
            {
                adaptiveCard["msteams"] = msteams;
            }

            var envelope = new Dictionary<string, object>
            {
                { "type", "message" },
                {
                    "attachments",
                    new[]
                    {
                        new Dictionary<string, object>
                        {
                            { "contentType", "application/vnd.microsoft.card.adaptive" },
                            { "content", adaptiveCard },
                        },
                    }
                },
            };

            return JsonSerializer.Serialize(envelope);
        }

        private static string Truncate(string value, int max)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            return value.Length <= max ? value : value.Substring(0, max) + "...";
        }
    }
}
