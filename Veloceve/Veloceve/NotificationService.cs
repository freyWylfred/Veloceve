using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Mail;
using System.Threading;
using System.Threading.Tasks;

namespace Veloceve
{
    /// <summary>
    /// Result of evaluating a Review Board post against the configured trigger keywords.
    /// </summary>
    public sealed class NotificationEvaluation
    {
        public bool ShouldSend { get; init; }
        public List<string> MatchedKeywords { get; init; } = new();
    }

    /// <summary>
    /// Sends notification emails when a Review Board review request contains
    /// any configured trigger keywords.
    /// </summary>
    public static class NotificationService
    {
        /// <summary>
        /// Returns the keywords that occur in <paramref name="content"/>.
        /// Matching is case-insensitive.
        /// </summary>
        public static NotificationEvaluation Evaluate(NotificationSettings settings, string content)
        {
            if (settings is null || !settings.IsEnabled || string.IsNullOrEmpty(content))
            {
                return new NotificationEvaluation { ShouldSend = false };
            }

            var matched = new List<string>();
            foreach (string keyword in settings.TriggerKeywords)
            {
                if (string.IsNullOrEmpty(keyword)) continue;
                if (content.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    matched.Add(keyword);
                }
            }

            return new NotificationEvaluation
            {
                ShouldSend = matched.Count > 0,
                MatchedKeywords = matched,
            };
        }

        /// <summary>
        /// Sends a notification email using the configured SMTP settings.
        /// </summary>
        public static async Task SendAsync(
            NotificationSettings settings,
            IEnumerable<string> matchedKeywords,
            string reviewRequestUrl,
            int reviewRequestId,
            string summary,
            string description,
            CancellationToken cancellationToken = default)
        {
            if (settings is null || !settings.IsEnabled)
            {
                throw new InvalidOperationException("Notification settings are not configured.");
            }

            var keywords = matchedKeywords?.ToList() ?? new List<string>();
            string keywordList = keywords.Count == 0 ? "(none)" : string.Join(", ", keywords);

            string subject =
                $"[Review Board] Trigger keyword matched: {keywordList} (request #{reviewRequestId})";

            string body =
                $"A Review Board request was published that contains a trigger keyword.\n\n" +
                $"Matched keywords : {keywordList}\n" +
                $"Review request   : #{reviewRequestId}\n" +
                $"URL              : {reviewRequestUrl}\n" +
                $"Summary          : {summary}\n\n" +
                $"--- Description ---\n{description}\n";

            using var smtp = new SmtpClient(settings.Smtp.Host, settings.Smtp.Port)
            {
                EnableSsl = settings.Smtp.EnableSsl,
                DeliveryMethod = SmtpDeliveryMethod.Network,
            };

            if (!string.IsNullOrEmpty(settings.Smtp.Username))
            {
                smtp.Credentials = new NetworkCredential(
                    settings.Smtp.Username, settings.Smtp.Password ?? string.Empty);
            }

            using var message = new MailMessage
            {
                From = new MailAddress(settings.Smtp.From),
                Subject = subject,
                Body = body,
                IsBodyHtml = false,
            };

            foreach (string recipient in settings.Recipients)
            {
                if (!string.IsNullOrWhiteSpace(recipient))
                {
                    message.To.Add(recipient.Trim());
                }
            }

            if (message.To.Count == 0)
            {
                throw new InvalidOperationException("No notification recipients configured.");
            }

            await smtp.SendMailAsync(message, cancellationToken).ConfigureAwait(false);
        }
    }
}
