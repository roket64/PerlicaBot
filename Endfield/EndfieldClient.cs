using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Endfield;

// http.BaseAddress는 "https://enka.network/api/"로, User-Agent는 호출하는 쪽에서 설정해서 넘겨줘야 함.
public sealed class EndfieldClient(HttpClient http)
{
  // Web 기본값: camelCase + 대소문자 무시
  private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

  /// <summary>Enka에서 UID에 해당하는 플레이어 프로필을 조회함.</summary>
  public async Task<EnkaProfile> GetPlayerAsync(string uid, CancellationToken ct = default)
  {
    if (string.IsNullOrEmpty(uid) || !uid.All(char.IsAsciiDigit))
      throw new ArgumentException("UID는 숫자만 가능합니다.", nameof(uid));

    using var res = await http.GetAsync($"ef/uid/{uid}", ct);
    if (!res.IsSuccessStatusCode)
      throw new EnkaException(res.StatusCode);

    return await res.Content.ReadFromJsonAsync<EnkaProfile>(JsonOptions, ct)
      ?? throw new EnkaException(res.StatusCode);
  }
}

/// <summary>Enka API가 실패 상태 코드를 돌려줬을 때 던지는 예외.</summary>
public sealed class EnkaException(HttpStatusCode status) : Exception(Describe(status))
{
  public HttpStatusCode Status { get; } = status;

  /// <summary>Enka 상태 코드를 오류 메시지로 바꿈.</summary>
  private static string Describe(HttpStatusCode s) => (int)s switch
  {
    400 => "Invalid UID Format",
    404 => "Player Not Found",
    424 => "Game Maintenance",
    429 => "Rate Limit",
    500 => "Enka Server Error",
    503 => "Enka Service Error",
    _ => $"Unexpected Code {(int)s}"
  };
}
