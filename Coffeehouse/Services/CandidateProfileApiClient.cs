using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Coffeehouse.Models;
using Microsoft.Extensions.Logging;

namespace Coffeehouse.Services;

/// <summary>
/// Default HTTP implementation of <see cref="ICandidateProfileApiClient"/> wrapping all candidate profile,
/// verification, and video upload endpoints with standardized <see cref="ApiResult"/> error mapping.
/// </summary>
public class CandidateProfileApiClient : ICandidateProfileApiClient
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<CandidateProfileApiClient> _logger;
    private readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    /// <summary>
    /// Initializes a new instance of <see cref="CandidateProfileApiClient"/>.
    /// </summary>
    public CandidateProfileApiClient(HttpClient httpClient, ILogger<CandidateProfileApiClient> logger)
    {
        _httpClient = httpClient;
        _logger = logger;
    }

    public async Task<ApiResult<List<CandidateProfileDisplay>>> GetProfilesAsync(string? ocdId = null, string? search = null)
    {
        _logger.LogInformation("Calling GET api/candidateprofiles (ocdId: {OcdId})", ocdId);

        try
        {
            var url = "api/candidateprofiles";
            if (!string.IsNullOrWhiteSpace(ocdId))
            {
                url += $"?ocdId={Uri.EscapeDataString(ocdId.Trim())}";
            }

            var response = await _httpClient.GetAsync(url);
            if (response.IsSuccessStatusCode)
            {
                var content = await response.Content.ReadAsStringAsync();
                var profiles = JsonSerializer.Deserialize<List<CandidateProfileDisplay>>(content, _jsonOptions) ?? new();

                if (!string.IsNullOrWhiteSpace(search))
                {
                    var term = search.Trim();
                    profiles = profiles.Where(p =>
                        p != null && (
                            (p.Name != null && p.Name.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                            (p.OcdId != null && p.OcdId.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                            (p.Bio != null && p.Bio.Contains(term, StringComparison.OrdinalIgnoreCase)))
                    ).ToList();
                }

                return ApiResult<List<CandidateProfileDisplay>>.Success(profiles, response.StatusCode);
            }

            var problem = await TryReadProblemDetailsAsync(response);
            return ApiResult<List<CandidateProfileDisplay>>.Failure(response.StatusCode, problem);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "Network failure reaching api/candidateprofiles.");
            return ApiResult<List<CandidateProfileDisplay>>.Failure(HttpStatusCode.ServiceUnavailable, networkError: "Can't reach the API. Is it running?");
        }
        catch (OperationCanceledException ex)
        {
            _logger.LogError(ex, "Timeout reaching api/candidateprofiles.");
            return ApiResult<List<CandidateProfileDisplay>>.Failure(HttpStatusCode.RequestTimeout, networkError: "Can't reach the API. Is it running?");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting candidate profiles.");
            return ApiResult<List<CandidateProfileDisplay>>.Failure(HttpStatusCode.InternalServerError, networkError: ex.Message);
        }
    }

    public async Task<ApiResult<CandidateProfileDisplay>> GetProfileAsync(int id)
    {
        _logger.LogInformation("Calling GET api/candidateprofiles/{Id}", id);

        try
        {
            var response = await _httpClient.GetAsync($"api/candidateprofiles/{id}");
            if (response.IsSuccessStatusCode)
            {
                var content = await response.Content.ReadAsStringAsync();
                var profile = JsonSerializer.Deserialize<CandidateProfileDisplay>(content, _jsonOptions);
                return profile != null
                    ? ApiResult<CandidateProfileDisplay>.Success(profile, response.StatusCode)
                    : ApiResult<CandidateProfileDisplay>.Failure(HttpStatusCode.NotFound);
            }

            var problem = await TryReadProblemDetailsAsync(response);
            return ApiResult<CandidateProfileDisplay>.Failure(response.StatusCode, problem);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "Network failure reaching api/candidateprofiles/{Id}.", id);
            return ApiResult<CandidateProfileDisplay>.Failure(HttpStatusCode.ServiceUnavailable, networkError: "Can't reach the API. Is it running?");
        }
        catch (OperationCanceledException ex)
        {
            _logger.LogError(ex, "Timeout reaching api/candidateprofiles/{Id}.", id);
            return ApiResult<CandidateProfileDisplay>.Failure(HttpStatusCode.RequestTimeout, networkError: "Can't reach the API. Is it running?");
        }
    }

    public async Task<ApiResult<CandidateProfileDisplay>> CreateProfileAsync(SaveCandidateProfileDto dto)
    {
        _logger.LogInformation("Calling POST api/candidateprofiles for '{Name}'", dto.Name);

        try
        {
            var json = JsonSerializer.Serialize(dto, _jsonOptions);
            var content = new StringContent(json, Encoding.UTF8, "application/json");

            var response = await _httpClient.PostAsync("api/candidateprofiles", content);
            if (response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync();
                var created = JsonSerializer.Deserialize<CandidateProfileDisplay>(body, _jsonOptions);
                return created != null
                    ? ApiResult<CandidateProfileDisplay>.Success(created, response.StatusCode)
                    : ApiResult<CandidateProfileDisplay>.Success(new CandidateProfileDisplay { Name = dto.Name, OcdId = dto.OcdId }, response.StatusCode);
            }

            var problem = await TryReadProblemDetailsAsync(response);
            return ApiResult<CandidateProfileDisplay>.Failure(response.StatusCode, problem);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "Network failure creating candidate profile.");
            return ApiResult<CandidateProfileDisplay>.Failure(HttpStatusCode.ServiceUnavailable, networkError: "Can't reach the API. Is it running?");
        }
        catch (OperationCanceledException ex)
        {
            _logger.LogError(ex, "Timeout creating candidate profile.");
            return ApiResult<CandidateProfileDisplay>.Failure(HttpStatusCode.RequestTimeout, networkError: "Can't reach the API. Is it running?");
        }
    }

    public async Task<ApiResult> UpdateProfileAsync(int id, SaveCandidateProfileDto dto)
    {
        _logger.LogInformation("Calling PUT api/candidateprofiles/{Id}", id);

        try
        {
            var json = JsonSerializer.Serialize(dto, _jsonOptions);
            var content = new StringContent(json, Encoding.UTF8, "application/json");

            var response = await _httpClient.PutAsync($"api/candidateprofiles/{id}", content);
            if (response.IsSuccessStatusCode)
            {
                return ApiResult.NoContent();
            }

            var problem = await TryReadProblemDetailsAsync(response);
            return ApiResult.Failure(response.StatusCode, problem);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "Network failure updating candidate profile {Id}.", id);
            return ApiResult.Failure(HttpStatusCode.ServiceUnavailable, networkError: "Can't reach the API. Is it running?");
        }
        catch (OperationCanceledException ex)
        {
            _logger.LogError(ex, "Timeout updating candidate profile {Id}.", id);
            return ApiResult.Failure(HttpStatusCode.RequestTimeout, networkError: "Can't reach the API. Is it running?");
        }
    }

    public async Task<ApiResult> DeleteProfileAsync(int id)
    {
        _logger.LogInformation("Calling DELETE api/candidateprofiles/{Id}", id);

        try
        {
            var response = await _httpClient.DeleteAsync($"api/candidateprofiles/{id}");
            if (response.IsSuccessStatusCode)
            {
                return ApiResult.NoContent();
            }

            var problem = await TryReadProblemDetailsAsync(response);
            return ApiResult.Failure(response.StatusCode, problem);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "Network failure deleting candidate profile {Id}.", id);
            return ApiResult.Failure(HttpStatusCode.ServiceUnavailable, networkError: "Can't reach the API. Is it running?");
        }
        catch (OperationCanceledException ex)
        {
            _logger.LogError(ex, "Timeout deleting candidate profile {Id}.", id);
            return ApiResult.Failure(HttpStatusCode.RequestTimeout, networkError: "Can't reach the API. Is it running?");
        }
    }

    public async Task<ApiResult<CandidateProfileDisplay>> RequestVerificationAsync(int id, RequestVerificationDto dto)
    {
        _logger.LogInformation("Calling POST api/candidateprofiles/{Id}/verification-request", id);
        return await PostJsonAsync<RequestVerificationDto, CandidateProfileDisplay>(
            $"api/candidateprofiles/{id}/verification-request", dto, "requesting verification");
    }

    public async Task<ApiResult<CandidateProfileDisplay>> ReviewVerificationAsync(int id, ReviewVerificationDto dto)
    {
        _logger.LogInformation("Calling POST api/candidateprofiles/{Id}/verify (Approve: {Approve})", id, dto.Approve);
        return await PostJsonAsync<ReviewVerificationDto, CandidateProfileDisplay>(
            $"api/candidateprofiles/{id}/verify", dto, "reviewing verification");
    }

    public async Task<ApiResult<Video>> AddVideoUrlAsync(int id, SaveVideoDto dto)
    {
        _logger.LogInformation("Calling POST api/candidateprofiles/{Id}/videos", id);
        return await PostJsonAsync<SaveVideoDto, Video>(
            $"api/candidateprofiles/{id}/videos", dto, "adding video URL");
    }

    public async Task<ApiResult<Video>> UploadVideoAsync(int id, string title, string filePath)
    {
        _logger.LogInformation("Uploading video file '{FilePath}' to api/candidateprofiles/{Id}/videos/upload", filePath, id);

        try
        {
            using var form = new MultipartFormDataContent();
            form.Add(new StringContent(title), "title");

            await using var fileStream = File.OpenRead(filePath);
            using var streamContent = new StreamContent(fileStream);
            var ext = Path.GetExtension(filePath).ToLowerInvariant();
            var contentType = ext switch
            {
                ".mov" => "video/quicktime",
                ".webm" => "video/webm",
                _ => "video/mp4"
            };
            streamContent.Headers.ContentType = new MediaTypeHeaderValue(contentType);
            form.Add(streamContent, "file", Path.GetFileName(filePath));

            var response = await _httpClient.PostAsync($"api/candidateprofiles/{id}/videos/upload", form);
            if (response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync();
                var video = JsonSerializer.Deserialize<Video>(body, _jsonOptions);
                return video != null
                    ? ApiResult<Video>.Success(video, response.StatusCode)
                    : ApiResult<Video>.Failure(HttpStatusCode.InternalServerError, networkError: "Empty response from server.");
            }

            var problem = await TryReadProblemDetailsAsync(response);
            return ApiResult<Video>.Failure(response.StatusCode, problem);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "Network failure uploading video for profile {Id}.", id);
            return ApiResult<Video>.Failure(HttpStatusCode.ServiceUnavailable, networkError: "Can't reach the API. Is it running?");
        }
        catch (OperationCanceledException ex)
        {
            _logger.LogError(ex, "Timeout uploading video for profile {Id}.", id);
            return ApiResult<Video>.Failure(HttpStatusCode.RequestTimeout, networkError: "Video upload timed out.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error uploading video for profile {Id}.", id);
            return ApiResult<Video>.Failure(HttpStatusCode.InternalServerError, networkError: ex.Message);
        }
    }

    public async Task<ApiResult<CandidateProfileDisplay>> ClaimAsync(int candidateId)
    {
        _logger.LogInformation("Calling POST api/candidateprofiles/claim for ballot candidate {CandidateId}", candidateId);
        return await PostJsonAsync<ClaimCandidateDto, CandidateProfileDisplay>(
            "api/candidateprofiles/claim", new ClaimCandidateDto { CandidateId = candidateId }, "claiming candidate profile");
    }

    public async Task<ApiResult<List<CandidateProfileDisplay>>> GetPendingProfilesAsync()
    {
        _logger.LogInformation("Calling GET api/candidateprofiles/pending");
        try
        {
            var response = await _httpClient.GetAsync("api/candidateprofiles/pending");
            if (response.IsSuccessStatusCode)
            {
                var content = await response.Content.ReadAsStringAsync();
                var profiles = JsonSerializer.Deserialize<List<CandidateProfileDisplay>>(content, _jsonOptions) ?? new();
                return ApiResult<List<CandidateProfileDisplay>>.Success(profiles, response.StatusCode);
            }

            var problem = await TryReadProblemDetailsAsync(response);
            return ApiResult<List<CandidateProfileDisplay>>.Failure(response.StatusCode, problem);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "Network failure reaching api/candidateprofiles/pending.");
            return ApiResult<List<CandidateProfileDisplay>>.Failure(HttpStatusCode.ServiceUnavailable, networkError: "Can't reach the API. Is it running?");
        }
        catch (OperationCanceledException ex)
        {
            _logger.LogError(ex, "Timeout reaching api/candidateprofiles/pending.");
            return ApiResult<List<CandidateProfileDisplay>>.Failure(HttpStatusCode.RequestTimeout, networkError: "Can't reach the API. Is it running?");
        }
    }

    private async Task<ApiResult<TResponse>> PostJsonAsync<TRequest, TResponse>(string url, TRequest payload, string actionDescription)
    {
        try
        {
            var json = JsonSerializer.Serialize(payload, _jsonOptions);
            var content = new StringContent(json, Encoding.UTF8, "application/json");
            var response = await _httpClient.PostAsync(url, content);
            if (response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync();
                var value = JsonSerializer.Deserialize<TResponse>(body, _jsonOptions);
                return value != null
                    ? ApiResult<TResponse>.Success(value, response.StatusCode)
                    : ApiResult<TResponse>.Failure(HttpStatusCode.InternalServerError, networkError: "Empty response from server.");
            }

            var problem = await TryReadProblemDetailsAsync(response);
            return ApiResult<TResponse>.Failure(response.StatusCode, problem);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "Network failure while {Action}.", actionDescription);
            return ApiResult<TResponse>.Failure(HttpStatusCode.ServiceUnavailable, networkError: "Can't reach the API. Is it running?");
        }
        catch (OperationCanceledException ex)
        {
            _logger.LogError(ex, "Timeout while {Action}.", actionDescription);
            return ApiResult<TResponse>.Failure(HttpStatusCode.RequestTimeout, networkError: "Can't reach the API. Is it running?");
        }
    }

    private async Task<ProblemDetailsDto?> TryReadProblemDetailsAsync(HttpResponseMessage response)
    {
        try
        {
            var content = await response.Content.ReadAsStringAsync();
            if (string.IsNullOrWhiteSpace(content)) return null;

            return JsonSerializer.Deserialize<ProblemDetailsDto>(content, _jsonOptions);
        }
        catch
        {
            return null;
        }
    }
}
