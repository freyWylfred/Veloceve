using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Veloceve
{
    /// <summary>
    /// Template content used to guide the OpenAI prompt that proposes a Review Board
    /// review request from an xlsx defect ticket. The template is a plain-text file
    /// divided into three sections, marked with [Title], [Description], and [Test]
    /// (case-insensitive). Anything before the first section header is ignored.
    /// </summary>
    public sealed class ReviewTemplate
    {
        public string Title { get; init; } = string.Empty;
        public string Description { get; init; } = string.Empty;
        public string Test { get; init; } = string.Empty;

        public bool IsEmpty =>
            string.IsNullOrWhiteSpace(Title) &&
            string.IsNullOrWhiteSpace(Description) &&
            string.IsNullOrWhiteSpace(Test);

        /// <summary>
        /// Renders the template as text suitable for inclusion in an OpenAI prompt.
        /// </summary>
        public string ToPromptText()
        {
            var sb = new StringBuilder();
            sb.AppendLine("[Title]");
            sb.AppendLine(Title);
            sb.AppendLine();
            sb.AppendLine("[Description]");
            sb.AppendLine(Description);
            sb.AppendLine();
            sb.AppendLine("[Test]");
            sb.AppendLine(Test);
            return sb.ToString();
        }
    }

    /// <summary>
    /// Loads a <see cref="ReviewTemplate"/> from a plain-text file.
    /// </summary>
    public static class ReviewTemplateLoader
    {
        public const string DefaultFileName = "review-template.txt";

        private static readonly Dictionary<string, string> SectionAliases =
            new(StringComparer.OrdinalIgnoreCase)
            {
                { "title", "title" },
                { "summary", "title" },
                { "タイトル", "title" },
                { "description", "description" },
                { "desc", "description" },
                { "説明", "description" },
                { "test", "test" },
                { "tests", "test" },
                { "テスト", "test" },
                { "テスト内容", "test" },
            };

        /// <summary>
        /// Resolves the template path. Search order:
        /// 1. <paramref name="explicitPath"/> if provided.
        /// 2. The path stored under [template].Path in config.ini. UNC paths
        ///    such as <c>\\server\share\review-template.txt</c> are supported
        ///    so the template can live on a shared folder.
        /// 3. <c>review-template.txt</c> next to the application executable.
        /// </summary>
        public static string ResolvePath(string? explicitPath = null)
        {
            if (!string.IsNullOrWhiteSpace(explicitPath))
            {
                return explicitPath;
            }

            string? configured = TryReadConfiguredPath();
            if (!string.IsNullOrWhiteSpace(configured))
            {
                // Path.IsPathRooted returns true for both drive-rooted ("C:\...")
                // and UNC ("\\server\share\...") paths, so they are used as-is.
                if (Path.IsPathRooted(configured))
                {
                    return configured;
                }
                return Path.Combine(AppContext.BaseDirectory, configured);
            }

            return Path.Combine(AppContext.BaseDirectory, DefaultFileName);
        }

        public static bool TryLoad(out ReviewTemplate template, out string resolvedPath, string? explicitPath = null)
        {
            // First, try to assemble the template from per-section files
            // ([template] TitlePath / DescriptionPath / TestPath).
            var perSection = TryLoadPerSection();
            if (perSection is not null)
            {
                template = perSection.Value.Template;
                resolvedPath = perSection.Value.SourceDescription;
                return true;
            }

            resolvedPath = ResolvePath(explicitPath);
            if (!File.Exists(resolvedPath))
            {
                template = new ReviewTemplate();
                return false;
            }

            template = Load(resolvedPath);
            return true;
        }

        public static ReviewTemplate Load(string path)
        {
            if (!File.Exists(path))
            {
                throw new FileNotFoundException($"Template file not found: {path}", path);
            }

            string? currentSection = null;
            var buffers = new Dictionary<string, StringBuilder>(StringComparer.OrdinalIgnoreCase)
            {
                { "title", new StringBuilder() },
                { "description", new StringBuilder() },
                { "test", new StringBuilder() },
            };

            foreach (string rawLine in File.ReadAllLines(path))
            {
                string line = rawLine;
                string trimmed = line.Trim();

                if (trimmed.StartsWith("[", StringComparison.Ordinal) &&
                    trimmed.EndsWith("]", StringComparison.Ordinal) &&
                    trimmed.Length >= 2)
                {
                    string header = trimmed.Substring(1, trimmed.Length - 2).Trim();
                    if (SectionAliases.TryGetValue(header, out string? canonical))
                    {
                        currentSection = canonical;
                        continue;
                    }
                }

                if (currentSection is null)
                {
                    // Ignore any preamble before the first recognized section.
                    continue;
                }

                buffers[currentSection].AppendLine(line);
            }

            return new ReviewTemplate
            {
                Title = buffers["title"].ToString().Trim(),
                Description = buffers["description"].ToString().Trim(),
                Test = buffers["test"].ToString().Trim(),
            };
        }

        private static string? TryReadConfiguredPath()
        {
            try
            {
                string configPath = AppConfig.ResolveConfigPath();
                if (!File.Exists(configPath)) return null;

                var ini = IniFile.Parse(configPath);
                if (ini.TryGetValue("template", out var section) &&
                    section.TryGetValue("Path", out string? value) &&
                    !string.IsNullOrWhiteSpace(value))
                {
                    return value;
                }
            }
            catch
            {
                // Ignore configuration errors and fall back to the default location.
            }
            return null;
        }

        /// <summary>
        /// Reads [template] TitlePath / DescriptionPath / TestPath from config.ini and
        /// loads each file as plain text. At least one file must exist for the per-section
        /// load to succeed.
        /// </summary>
        private static (ReviewTemplate Template, string SourceDescription)? TryLoadPerSection()
        {
            try
            {
                string configPath = AppConfig.ResolveConfigPath();
                if (!File.Exists(configPath)) return null;

                var ini = IniFile.Parse(configPath);
                if (!ini.TryGetValue("template", out var section)) return null;

                // If [template] Path points to a directory, treat it as the base
                // directory for relative TitlePath / DescriptionPath / TestPath
                // entries so users can keep all section files in a shared folder.
                string? baseDir = null;
                if (section.TryGetValue("Path", out string? rawBase) &&
                    !string.IsNullOrWhiteSpace(rawBase) &&
                    Directory.Exists(rawBase))
                {
                    baseDir = rawBase;
                }

                string? titlePath = ResolveOptional(section, baseDir, "TitlePath", "Title", "TitleFile");
                string? descriptionPath = ResolveOptional(section, baseDir, "DescriptionPath", "Description", "DescriptionFile");
                string? testPath = ResolveOptional(section, baseDir, "TestPath", "Test", "TestFile");

                if (titlePath is null && descriptionPath is null && testPath is null)
                {
                    return null;
                }

                string title = ReadIfExists(titlePath);
                string description = ReadIfExists(descriptionPath);
                string test = ReadIfExists(testPath);

                var template = new ReviewTemplate
                {
                    Title = title.Trim(),
                    Description = description.Trim(),
                    Test = test.Trim(),
                };

                if (template.IsEmpty)
                {
                    return null;
                }

                string source = string.Join(", ", new[]
                {
                    titlePath is null ? null : $"title='{titlePath}'",
                    descriptionPath is null ? null : $"description='{descriptionPath}'",
                    testPath is null ? null : $"test='{testPath}'",
                }.Where(p => p is not null));

                return (template, source);
            }
            catch
            {
                return null;
            }
        }

        private static string? ResolveOptional(IDictionary<string, string> section, params string[] keys)
        {
            foreach (string key in keys)
            {
                if (section.TryGetValue(key, out string? raw) && !string.IsNullOrWhiteSpace(raw))
                {
                    if (Path.IsPathRooted(raw))
                    {
                        return raw;
                    }
                    return Path.Combine(AppContext.BaseDirectory, raw);
                }
            }
            return null;
        }

        private static string ReadIfExists(string? path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                return string.Empty;
            }
            return File.ReadAllText(path);
        }
    }
}
