using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Serilog;

namespace Endfield;

// http.BaseAddress는 "https://enka.network/api/"로, User-Agent는 호출하는 쪽에서 설정해서 넘겨줘야 함.
public sealed class EndfieldClient(HttpClient http)
{
  // Web 기본값: camelCase + 대소문자 무시
  private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

  // 캐시 타임
  private static readonly TimeSpan MinTtl = TimeSpan.FromSeconds(60);

  // UID -> (Task, 만료시간)
  private readonly Dictionary<string, (Task<EnkaProfile> Task, DateTimeOffset ExpiresAt)> cache = [];

  // cache를 읽고 쓸 때 잡는 Lock
  private readonly Lock cacheLock = new();

  /// <summary>Enka에서 UID에 해당하는 플레이어 프로필을 조회함. ttl이 남은 결과가 있거나 같은 UID 조회가 진행 중이면 Enka를 다시 부르지 않음.</summary>
  public Task<EnkaProfile> GetPlayerAsync(string uid, CancellationToken ct = default)
  {
    if (string.IsNullOrEmpty(uid) || !uid.All(char.IsAsciiDigit))
      throw new ArgumentException("UID는 숫자만 가능합니다.", nameof(uid));

    lock (cacheLock)
    {
      // ct는 이 호출자의 "기다리기"만 끊음. 공유 중인 조회 자체는 다른 사람도 기다리고 있으니 취소하지 않음
      if (cache.TryGetValue(uid, out var entry) && entry.ExpiresAt > DateTimeOffset.UtcNow)
      {
        Log.Verbose("프로필 캐시 사용 UID={Uid} ExpiresAt={ExpiresAt}", uid, entry.ExpiresAt);
        return entry.Task.WaitAsync(ct);
      }

      Log.Verbose("프로필 캐시 없음, Enka 호출 UID={Uid}", uid);

      // 진행 중에는 만료되지 않게 MaxValue로 둠. 끝나면 FetchAndCacheAsync가 실제 만료 시각으로 바꿈
      var task = FetchAndCacheAsync(uid);
      cache[uid] = (task, DateTimeOffset.MaxValue);
      return task.WaitAsync(ct);
    }
  }

  /// <summary>Enka를 호출하고 성공하면 ttl만큼 캐시, 실패하면 캐시에서 지움.</summary>
  private async Task<EnkaProfile> FetchAndCacheAsync(string uid)
  {
    // GetPlayerAsync의 lock 안에서 불리니까 일단 양보해서 lock 밖으로 나감.
    // 이게 없으면 첫 await 전에 동기적으로 실패했을 때 아래 catch의 Remove가 cache[uid] 등록보다 먼저 돌아서
    // 실패한 Task가 MaxValue로 영원히 남을 수 있음
    await Task.Yield();
    try
    {
      var profile = await FetchAsync(uid);
      var ttl = TimeSpan.FromSeconds(profile.Ttl);
      lock (cacheLock)
        cache[uid] = (Task.FromResult(profile), DateTimeOffset.UtcNow + (ttl > MinTtl ? ttl : MinTtl));
      Log.Verbose("프로필 캐시 저장 UID={Uid} Ttl={Ttl}s", uid, (ttl > MinTtl ? ttl : MinTtl).TotalSeconds);
      return profile;
    }
    catch
    {
      // 404, 429, 연결 실패는 캐시하지 않음. 기다리던 사람들은 같은 예외를 받고, 다음 요청은 다시 Enka를 부름
      lock (cacheLock)
        cache.Remove(uid);
      Log.Verbose("조회 실패로 프로필 캐시 제거 UID={Uid}", uid);
      throw;
    }
  }

  /// <summary>Enka에 실제로 요청을 보내 프로필을 받음. UID 검증은 GetPlayerAsync에서 끝난 상태.</summary>
  private async Task<EnkaProfile> FetchAsync(string uid)
  {
    using var res = await http.GetAsync($"ef/uid/{uid}");
    Log.Verbose("Enka 응답 UID={Uid} Status={Status}", uid, (int)res.StatusCode);
    if (!res.IsSuccessStatusCode)
      throw new EnkaException(res.StatusCode);

    return await res.Content.ReadFromJsonAsync<EnkaProfile>(JsonOptions)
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
