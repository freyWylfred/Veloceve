using System;
using System.Collections.Generic;
using System.IO;

namespace Veloceve
{
    /// <summary>
    /// OpenAI connection settings loaded from a config file.
    /// </summary>
    public sealed class OpenAISettings
    {
        public string ApiKey { get; init; } = string.Empty;
        public string Endpoint { get; init; } = "https://api.openai.com/v1";
        public string Model { get; init; } = "gpt-4o-mini";
        public string? Organization { get; init; }
        public string? Project { get; init; }
    }

    /// <summary>
    /// Minimal INI file parser. Supports sections in the form [section],
    /// key=value pairs, and ';' or '#' as comment markers.
    /// </summary>
    public static class IniFile
    {
        public static Dictionary<string, Dictionary<string, string>> Parse(string path)
        {
            if (!File.Exists(path))
            {
                throw new FileNotFoundException($"Configuration file not found: {path}", path);
            }

            var result = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            string currentSection = string.Empty;
            result[currentSection] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (string rawLine in File.ReadAllLines(path))
            {
                string line = rawLine.Trim();
                if (line.Length == 0 || line.StartsWith(";", StringComparison.Ordinal) ||
                    line.StartsWith("#", StringComparison.Ordinal))
                {
                    continue;
                }

                if (line.StartsWith("[", StringComparison.Ordinal) &&
                    line.EndsWith("]", StringComparison.Ordinal))
                {
                    currentSection = line.Substring(1, line.Length - 2).Trim();
                    if (!result.ContainsKey(currentSection))
                    {
                        result[currentSection] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    }
                    continue;
                }

                int separator = line.IndexOf('=');
                if (separator <= 0)
                {
                    continue;
                }

                string key = line.Substring(0, separator).Trim();
                string value = line.Substring(separator + 1).Trim();

                // Strip optional surrounding quotes.
                if (value.Length >= 2 &&
                    ((value.StartsWith("\"", StringComparison.Ordinal) && value.EndsWith("\"", StringComparison.Ordinal)) ||
                     (value.StartsWith("'", StringComparison.Ordinal) && value.EndsWith("'", StringComparison.Ordinal))))
                {
                    value = value.Substring(1, value.Length - 2);
                }

                result[currentSection][key] = value;
            }

            return result;
        }
    }

    /// <summary>
    /// Notification rules applied after a Review Board post.
    /// When the published review request contains any of <see cref="TriggerKeywords"/>,
    /// an email is sent to <see cref="Recipients"/> using <see cref="SmtpSettings"/>.
    /// </summary>
    public sealed class NotificationSettings
    {
        public List<string> TriggerKeywords { get; init; } = new();
        public List<string> Recipients { get; init; } = new();
        public SmtpSettings Smtp { get; init; } = new();

        public bool IsEnabled =>
            TriggerKeywords.Count > 0 &&
            Recipients.Count > 0 &&
            !string.IsNullOrWhiteSpace(Smtp.Host) &&
            !string.IsNullOrWhiteSpace(Smtp.From);
    }

    /// <summary>
    /// SMTP settings used to send notification emails.
    /// </summary>
    public sealed class SmtpSettings
    {
        public string Host { get; init; } = string.Empty;
        public int Port { get; init; } = 587;
        public bool EnableSsl { get; init; } = true;
        public string? Username { get; init; }
        public string? Password { get; init; }
        public string From { get; init; } = string.Empty;
    }

    /// <summary>
    /// A single mention target in Microsoft Teams.
    /// </summary>
    public sealed class TeamsMention
    {
        /// <summary>Display name shown in the message.</summary>
        public string Name { get; init; } = string.Empty;

        /// <summary>UPN (e.g. user@contoso.com) or Entra ID object id.</summary>
        public string Id { get; init; } = string.Empty;
    }

    /// <summary>
    /// Microsoft Teams notification settings.
    /// Posts an Adaptive Card with mentions to an incoming webhook URL
    /// (Power Automate / Teams "Workflows" or legacy Office 365 connector).
    /// </summary>
    public sealed class TeamsSettings
    {
        public string WebhookUrl { get; init; } = string.Empty;
        public List<TeamsMention> Mentions { get; init; } = new();

        /// <summary>
        /// Optional Teams-specific trigger keywords. When empty the keywords
        /// configured under [notification] are used.
        /// </summary>
        public List<string> TriggerKeywords { get; init; } = new();

        public bool IsEnabled => !string.IsNullOrWhiteSpace(WebhookUrl);
    }

    /// <summary>
    /// Loads <see cref="OpenAISettings"/> from a config.ini file.
    ///
    /// Expected layout:
    ///   [openai]
    ///   ApiKey=sk-...
    ///   Endpoint=https://api.openai.com/v1
    ///   Model=gpt-4o-mini
    ///   Organization=
    ///   Project=
    /// </summary>
    public static class AppConfig
    {
        public const string DefaultFileName = "config.ini";
        public const string OpenAISection = "openai";
        public const string NotificationSection = "notification";
        public const string SmtpSection = "smtp";
        public const string ReviewBoardSection = "reviewboard";
        public const string TeamsSection = "teams";

        /// <summary>
        /// Resolves the path of <c>config.ini</c>. The file is searched next to the
        /// running executable first, then in the current working directory.
        /// </summary>
        public static string ResolveConfigPath(string fileName = DefaultFileName)
        {
            string? baseDir = AppContext.BaseDirectory;
            if (!string.IsNullOrEmpty(baseDir))
            {
                string candidate = Path.Combine(baseDir, fileName);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }

            string cwdCandidate = Path.Combine(Directory.GetCurrentDirectory(), fileName);
            return cwdCandidate;
        }

        public static OpenAISettings LoadOpenAISettings(string? configPath = null)
        {
            string path = configPath ?? ResolveConfigPath();
            var ini = IniFile.Parse(path);

            if (!ini.TryGetValue(OpenAISection, out var section))
            {
                throw new InvalidOperationException(
                    $"Section [{OpenAISection}] was not found in '{path}'.");
            }

            string apiKey = GetValue(section, "ApiKey", "Key", "api_key");
            if (string.IsNullOrWhiteSpace(apiKey))
            {
                throw new InvalidOperationException(
                    $"OpenAI API key is missing. Set 'ApiKey' under [{OpenAISection}] in '{path}'.");
            }

            string endpoint = GetValue(section, "Endpoint", "BaseUrl", "endpoint");
            string model = GetValue(section, "Model", "model");
            string organization = GetValue(section, "Organization", "OrgId", "organization");
            string project = GetValue(section, "Project", "ProjectId", "project");

            return new OpenAISettings
            {
                ApiKey = apiKey,
                Endpoint = string.IsNullOrWhiteSpace(endpoint) ? "https://api.openai.com/v1" : endpoint,
                Model = string.IsNullOrWhiteSpace(model) ? "gpt-4o-mini" : model,
                Organization = string.IsNullOrWhiteSpace(organization) ? null : organization,
                Project = string.IsNullOrWhiteSpace(project) ? null : project,
            };
        }

        private static string GetValue(IDictionary<string, string> section, params string[] keys)
        {
            foreach (string key in keys)
            {
                if (section.TryGetValue(key, out string? value) && !string.IsNullOrWhiteSpace(value))
                {
                    return value;
                }
            }
            return string.Empty;
        }

        /// <summary>
        /// Loads notification settings (trigger keywords, recipient list, SMTP) from
        /// the [notification] and [smtp] sections of <c>config.ini</c>. Missing sections
        /// produce an instance with <see cref="NotificationSettings.IsEnabled"/> = false.
        /// </summary>
        public static NotificationSettings LoadNotificationSettings(string? configPath = null)
        {
            string path = configPath ?? ResolveConfigPath();
            if (!File.Exists(path))
            {
                return new NotificationSettings();
            }

            var ini = IniFile.Parse(path);

            var notification = ini.TryGetValue(NotificationSection, out var notif)
                ? notif : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var smtp = ini.TryGetValue(SmtpSection, out var smtpSection)
                ? smtpSection : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            string keywordsRaw = GetValue(notification, "TriggerKeywords", "Keywords", "Triggers");
            string recipientsRaw = GetValue(notification, "Recipients", "To", "MailTo");

            var keywords = SplitList(keywordsRaw);
            var recipients = SplitList(recipientsRaw);

            int port = 587;
            string portRaw = GetValue(smtp, "Port", "port");
            if (!string.IsNullOrWhiteSpace(portRaw) && int.TryParse(portRaw, out int parsed))
            {
                port = parsed;
            }

            bool enableSsl = true;
            string sslRaw = GetValue(smtp, "EnableSsl", "Ssl", "UseSsl");
            if (!string.IsNullOrWhiteSpace(sslRaw) && bool.TryParse(sslRaw, out bool parsedSsl))
            {
                enableSsl = parsedSsl;
            }

            return new NotificationSettings
            {
                TriggerKeywords = keywords,
                Recipients = recipients,
                Smtp = new SmtpSettings
                {
                    Host = GetValue(smtp, "Host", "Server"),
                    Port = port,
                    EnableSsl = enableSsl,
                    Username = NullIfEmpty(GetValue(smtp, "Username", "User")),
                    Password = NullIfEmpty(GetValue(smtp, "Password", "Pass")),
                    From = GetValue(smtp, "From", "Sender"),
                },
            };
        }

        private static List<string> SplitList(string raw)
        {
            var list = new List<string>();
            if (string.IsNullOrWhiteSpace(raw)) return list;

            foreach (string part in raw.Split(new[] { ',', ';', '|' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string trimmed = part.Trim();
                if (trimmed.Length > 0) list.Add(trimmed);
            }
            return list;
        }

        private static string? NullIfEmpty(string value) =>
            string.IsNullOrWhiteSpace(value) ? null : value;

        /// <summary>
        /// Loads Review Board login information from the [reviewboard] section.
        /// Returns <c>null</c> if no settings (server URL or credentials) are present.
        /// </summary>
        public static ReviewBoardSettings? LoadReviewBoardSettings(string? configPath = null)
        {
            string path = configPath ?? ResolveConfigPath();
            if (!File.Exists(path))
            {
                return null;
            }

            var ini = IniFile.Parse(path);
            if (!ini.TryGetValue(ReviewBoardSection, out var section))
            {
                return null;
            }

            string serverUrl = GetValue(section, "ServerUrl", "Server", "Url");
            string username = GetValue(section, "Username", "User");
            string secret = GetValue(section, "ApiToken", "Token", "Password", "Secret");
            string repository = GetValue(section, "Repository", "Repo");
            string groupsRaw = GetValue(section, "TargetGroups", "Groups", "ReviewGroups");
            string peopleRaw = GetValue(section, "TargetPeople", "Reviewers", "People");

            bool useToken = true;
            string useTokenRaw = GetValue(section, "UseApiToken", "UseToken");
            if (!string.IsNullOrWhiteSpace(useTokenRaw) && bool.TryParse(useTokenRaw, out bool parsedToken))
            {
                useToken = parsedToken;
            }
            else if (!string.IsNullOrWhiteSpace(GetValue(section, "Password")) &&
                     string.IsNullOrWhiteSpace(GetValue(section, "ApiToken", "Token")))
            {
                // If only a password was supplied, default to Basic auth.
                useToken = false;
            }

            if (string.IsNullOrWhiteSpace(serverUrl) &&
                string.IsNullOrWhiteSpace(username) &&
                string.IsNullOrWhiteSpace(secret))
            {
                return null;
            }

            return new ReviewBoardSettings
            {
                ServerUrl = serverUrl,
                Username = username,
                Secret = secret,
                UseApiToken = useToken,
                Repository = string.IsNullOrWhiteSpace(repository) ? null : repository,
                TargetGroups = SplitList(groupsRaw),
                TargetPeople = SplitList(peopleRaw),
            };
        }

        /// <summary>
        /// Loads Teams notification settings from the [teams] section of
        /// <c>config.ini</c>. Returns an instance with
        /// <see cref="TeamsSettings.IsEnabled"/> = false if the webhook URL is missing.
        ///
        /// Mention syntax accepted in the Mentions key (comma- or semicolon-separated):
        ///   "Display Name &lt;user@contoso.com&gt;"  or  "user@contoso.com"
        /// </summary>
        public static TeamsSettings LoadTeamsSettings(string? configPath = null)
        {
            string path = configPath ?? ResolveConfigPath();
            if (!File.Exists(path))
            {
                return new TeamsSettings();
            }

            var ini = IniFile.Parse(path);
            if (!ini.TryGetValue(TeamsSection, out var section))
            {
                return new TeamsSettings();
            }

            string webhookUrl = GetValue(section, "WebhookUrl", "Webhook", "Url");
            string mentionsRaw = GetValue(section, "Mentions", "Mention", "Users");
            string keywordsRaw = GetValue(section, "TriggerKeywords", "Keywords");

            return new TeamsSettings
            {
                WebhookUrl = webhookUrl,
                Mentions = ParseMentions(mentionsRaw),
                TriggerKeywords = SplitList(keywordsRaw),
            };
        }

        private static List<TeamsMention> ParseMentions(string raw)
        {
            var list = new List<TeamsMention>();
            if (string.IsNullOrWhiteSpace(raw)) return list;

            foreach (string part in raw.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string entry = part.Trim();
                if (entry.Length == 0) continue;

                string name;
                string id;

                int lt = entry.IndexOf('<');
                int gt = entry.IndexOf('>');
                if (lt > 0 && gt > lt)
                {
                    name = entry.Substring(0, lt).Trim();
                    id = entry.Substring(lt + 1, gt - lt - 1).Trim();
                }
                else
                {
                    id = entry;
                    int at = entry.IndexOf('@');
                    name = at > 0 ? entry.Substring(0, at) : entry;
                }

                if (id.Length == 0) continue;
                list.Add(new TeamsMention { Name = name, Id = id });
            }

            return list;
        }
    }
}
