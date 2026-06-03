using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Veloceve
{
    /// <summary>
    /// Settings used to authenticate against a Review Board server.
    /// </summary>
    public sealed class ReviewBoardSettings
    {
        public string ServerUrl { get; init; } = string.Empty;
        public string Username { get; init; } = string.Empty;

        /// <summary>
        /// Either an API token (recommended) or the user's password.
        /// </summary>
        public string Secret { get; init; } = string.Empty;

        public bool UseApiToken { get; init; } = true;

        /// <summary>
        /// Optional repository name configured on the Review Board server.
        /// Leave empty to create a review request without a repository.
        /// </summary>
        public string? Repository { get; init; }

        /// <summary>
        /// Optional list of Review Board group names to assign as reviewers.
        /// Mapped to the <c>target_groups</c> field on the review request draft.
        /// </summary>
        public List<string> TargetGroups { get; init; } = new();

        /// <summary>
        /// Optional list of Review Board usernames to assign as reviewers.
        /// Mapped to the <c>target_people</c> field on the review request draft.
        /// </summary>
        public List<string> TargetPeople { get; init; } = new();
    }

    /// <summary>
    /// Information about a posted review request.
    /// </summary>
    public sealed class ReviewBoardPostResult
    {
        public int ReviewRequestId { get; init; }
        public string AbsoluteUrl { get; init; } = string.Empty;
    }

    /// <summary>
    /// Minimal Review Board Web API client.
    /// See https://www.reviewboard.org/docs/manual/latest/webapi/ for the API reference.
    /// </summary>
    public sealed class ReviewBoardClient : IDisposable
    {
        private readonly HttpClient _http;
        private readonly ReviewBoardSettings _settings;
        private readonly Uri _baseUri;

        public ReviewBoardClient(ReviewBoardSettings settings)
        {
            if (settings is null) throw new ArgumentNullException(nameof(settings));
            if (string.IsNullOrWhiteSpace(settings.ServerUrl))
                throw new ArgumentException("Server URL is required.", nameof(settings));
            if (string.IsNullOrWhiteSpace(settings.Username))
                throw new ArgumentException("Username is required.", nameof(settings));
            if (string.IsNullOrWhiteSpace(settings.Secret))
                throw new ArgumentException("API token or password is required.", nameof(settings));

            _settings = settings;

            string serverUrl = settings.ServerUrl.TrimEnd('/');
            _baseUri = new Uri(serverUrl + "/", UriKind.Absolute);

            _http = new HttpClient
            {
                BaseAddress = _baseUri,
                Timeout = TimeSpan.FromMinutes(2),
            };

            if (settings.UseApiToken)
            {
                // Review Board accepts API tokens via the "token" Authorization scheme.
                _http.DefaultRequestHeaders.Authorization =
                    new AuthenticationHeaderValue("token", settings.Secret);
            }
            else
            {
                string raw = settings.Username + ":" + settings.Secret;
                string encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(raw));
                _http.DefaultRequestHeaders.Authorization =
                    new AuthenticationHeaderValue("Basic", encoded);
            }

            _http.DefaultRequestHeaders.Accept.Add(
                new MediaTypeWithQualityHeaderValue("application/json"));
        }

        /// <summary>
        /// Posts a new review request and uploads <paramref name="fileBytes"/> as a file
        /// attachment. The draft is then published so reviewers can see it.
        /// </summary>
        public async Task<ReviewBoardPostResult> PostFileAttachmentAsync(
            string summary,
            string description,
            string fileName,
            byte[] fileBytes,
            CancellationToken cancellationToken = default)
        {
            if (fileBytes is null) throw new ArgumentNullException(nameof(fileBytes));

            // 1. Create the review request.
            var createForm = new MultipartFormDataContent();
            if (!string.IsNullOrWhiteSpace(_settings.Repository))
            {
                createForm.Add(new StringContent(_settings.Repository), "repository");
            }

            using var createResponse = await _http.PostAsync(
                "api/review-requests/", createForm, cancellationToken).ConfigureAwait(false);
            string createBody = await createResponse.Content
                .ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            EnsureSuccess(createResponse, createBody, "creating review request");

            using var createDoc = JsonDocument.Parse(createBody);
            var requestElement = createDoc.RootElement.GetProperty("review_request");
            int reviewRequestId = requestElement.GetProperty("id").GetInt32();
            string absoluteUrl = requestElement.TryGetProperty("absolute_url", out var urlEl)
                ? urlEl.GetString() ?? string.Empty
                : new Uri(_baseUri, $"r/{reviewRequestId}/").ToString();

            // 2. Upload the file attachment.
            using (var attachmentForm = new MultipartFormDataContent())
            {
                var fileContent = new ByteArrayContent(fileBytes);
                fileContent.Headers.ContentType =
                    new MediaTypeHeaderValue("application/octet-stream");
                attachmentForm.Add(fileContent, "path", fileName);

                if (!string.IsNullOrWhiteSpace(summary))
                {
                    attachmentForm.Add(new StringContent(summary), "caption");
                }

                using var attachmentResponse = await _http.PostAsync(
                    $"api/review-requests/{reviewRequestId}/file-attachments/",
                    attachmentForm,
                    cancellationToken).ConfigureAwait(false);
                string attachmentBody = await attachmentResponse.Content
                    .ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                EnsureSuccess(attachmentResponse, attachmentBody, "uploading file attachment");
            }

            // 3. Update the draft with the summary/description.
            using (var draftForm = new MultipartFormDataContent())
            {
                draftForm.Add(new StringContent(string.IsNullOrWhiteSpace(summary)
                    ? fileName : summary), "summary");
                draftForm.Add(new StringContent(description ?? string.Empty), "description");

                using var draftResponse = await _http.PutAsync(
                    $"api/review-requests/{reviewRequestId}/draft/",
                    draftForm,
                    cancellationToken).ConfigureAwait(false);
                string draftBody = await draftResponse.Content
                    .ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                EnsureSuccess(draftResponse, draftBody, "updating draft");
            }

            // 4. Publish the draft.
            using (var publishForm = new MultipartFormDataContent())
            {
                publishForm.Add(new StringContent("true"), "public");

                using var publishResponse = await _http.PutAsync(
                    $"api/review-requests/{reviewRequestId}/draft/",
                    publishForm,
                    cancellationToken).ConfigureAwait(false);
                string publishBody = await publishResponse.Content
                    .ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                EnsureSuccess(publishResponse, publishBody, "publishing review request");
            }

            string fullUrl = absoluteUrl;
            if (!Uri.IsWellFormedUriString(fullUrl, UriKind.Absolute))
            {
                fullUrl = new Uri(_baseUri, fullUrl.TrimStart('/')).ToString();
            }

            return new ReviewBoardPostResult
            {
                ReviewRequestId = reviewRequestId,
                AbsoluteUrl = fullUrl,
            };
        }

        /// <summary>
        /// Posts a "Ship It!" review on the specified review request. This creates
        /// a review with <c>ship_it=true</c> and publishes it so the review
        /// request is marked as approved.
        ///
        /// <paramref name="level"/> (e.g. "1R", "2R", "3R") is prepended to the
        /// review body so multi-level Ship It workflows used by some Review Board
        /// installations can identify the approval tier. The same value is also
        /// stored in <c>extra_data.ship_it_level</c>.
        ///
        /// See https://www.reviewboard.org/docs/manual/latest/webapi/2.0/resources/review-list/#webapi2.0-review-list-resource
        /// </summary>
        public async Task ShipItAsync(
            int reviewRequestId,
            string? bodyTop = null,
            string? level = null,
            CancellationToken cancellationToken = default)
        {
            string normalizedLevel = (level ?? string.Empty).Trim();
            string composedBody = ComposeShipItBody(normalizedLevel, bodyTop);

            // 1. Create the review draft with ship_it = true.
            using (var form = new MultipartFormDataContent())
            {
                form.Add(new StringContent("true"), "ship_it");
                if (!string.IsNullOrWhiteSpace(composedBody))
                {
                    form.Add(new StringContent(composedBody), "body_top");
                }
                if (!string.IsNullOrEmpty(normalizedLevel))
                {
                    // Stored as a custom field that survives even if a Review Board
                    // extension is later added to surface the level natively.
                    form.Add(new StringContent(normalizedLevel), "extra_data.ship_it_level");
                }

                using var response = await _http.PostAsync(
                    $"api/review-requests/{reviewRequestId}/reviews/",
                    form,
                    cancellationToken).ConfigureAwait(false);
                string body = await response.Content
                    .ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                EnsureSuccess(response, body, "creating Ship It review");

                // 2. Publish the new review so it becomes visible.
                using var doc = JsonDocument.Parse(body);
                if (!doc.RootElement.TryGetProperty("review", out var review) ||
                    !review.TryGetProperty("id", out var idElement))
                {
                    throw new InvalidOperationException(
                        "Review Board response did not include the new review id.");
                }
                int reviewId = idElement.GetInt32();

                using var publishForm = new MultipartFormDataContent
                {
                    { new StringContent("true"), "public" },
                };

                using var publishResponse = await _http.PutAsync(
                    $"api/review-requests/{reviewRequestId}/reviews/{reviewId}/",
                    publishForm,
                    cancellationToken).ConfigureAwait(false);
                string publishBody = await publishResponse.Content
                    .ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                EnsureSuccess(publishResponse, publishBody, "publishing Ship It review");
            }
        }

        private static string JoinNames(IEnumerable<string>? names)
        {
            if (names is null) return string.Empty;
            var cleaned = new List<string>();
            foreach (string n in names)
            {
                if (string.IsNullOrWhiteSpace(n)) continue;
                cleaned.Add(n.Trim());
            }
            return string.Join(",", cleaned);
        }

        private static string ComposeShipItBody(string level, string? userBody)
        {
            string banner = string.IsNullOrEmpty(level) ? "Ship It!" : $"{level} Ship It!";
            if (string.IsNullOrWhiteSpace(userBody))
            {
                return banner;
            }
            return banner + "\n\n" + userBody.Trim();
        }

        private static void EnsureSuccess(HttpResponseMessage response, string body, string action)
        {
            if (response.IsSuccessStatusCode)
            {
                return;
            }

            string message = $"Review Board API error while {action}: " +
                             $"HTTP {(int)response.StatusCode} {response.ReasonPhrase}.";

            // Try to extract a human-readable error message from the JSON body.
            try
            {
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.TryGetProperty("err", out var err) &&
                    err.TryGetProperty("msg", out var msg))
                {
                    message += " " + msg.GetString();
                }
            }
            catch
            {
                // Body was not JSON; fall back to including the raw payload.
                if (!string.IsNullOrWhiteSpace(body))
                {
                    message += " " + body;
                }
            }

            throw new InvalidOperationException(message);
        }

        public void Dispose() => _http.Dispose();
    }
}
