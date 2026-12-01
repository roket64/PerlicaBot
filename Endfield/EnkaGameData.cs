using System.Reflection;
using System.Text.Json;

namespace Endfield;

// Enka 매핑 테이블(store/ef)에서 필요한 부분만 뽑아 둔 Data/enka-assets.json으로 ID를 이미지로 바꿔줌.
// 테이블은 DLL에 포함된 리소스라 네트워크를 안 쓰고, 이미지만 enka.network에서 받아 메모리에 캐시함.
public sealed class EnkaGameData(HttpClient http)
{
  private const string AssetBase = "https://enka.network";

  private static readonly AssetTable Assets = LoadAssets();

  private readonly Dictionary<string, byte[]> images = [];

  // 프로필 사진 (BusinessCard.UserAvatarId)
  public Task<byte[]?> GetAvatarAsync(int id, CancellationToken ct = default) => GetIconAsync(Assets.Pfps, id, ct);

  // 명함 배경 (BusinessCard.BusinessCardTopicId)
  public Task<byte[]?> GetNamecardAsync(int id, CancellationToken ct = default) => GetIconAsync(Assets.Namecards, id, ct);

  // 테이블에 없는 ID(새 패치)거나 이미지를 못 받으면 null. 카드는 이미지 없이도 그릴 수 있게 하려는 것
  private async Task<byte[]?> GetIconAsync(Dictionary<string, string> table, int id, CancellationToken ct)
  {
    if (!table.TryGetValue(id.ToString(), out var path))
      return null;

    try
    {
      return await DownloadImageAsync(AssetBase + path, ct);
    }
    catch (HttpRequestException)
    {
      return null;
    }
  }

  /// <summary>이미지를 받아 바이트로 반환함. 같은 URL은 메모리 캐시에서 꺼냄.</summary>
  private async Task<byte[]> DownloadImageAsync(string url, CancellationToken ct)
  {
    lock (images)
      if (images.TryGetValue(url, out var cached))
        return cached;

    var bytes = await http.GetByteArrayAsync(url, ct);
    lock (images)
      images[url] = bytes;
    return bytes;
  }

  /// <summary>DLL에 포함된 enka-assets.json 리소스를 읽어 ID→경로 테이블로 역직렬화함.</summary>
  private static AssetTable LoadAssets()
  {
    using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Endfield.enka-assets.json")
      ?? throw new InvalidOperationException("Endfield.enka-assets.json 리소스가 없음");
    return JsonSerializer.Deserialize<AssetTable>(stream, new JsonSerializerOptions(JsonSerializerDefaults.Web))
      ?? throw new InvalidOperationException("enka-assets.json을 읽지 못함");
  }

  /// <summary>enka-assets.json의 구조. 각 테이블은 ID 문자열을 enka.network 이미지 경로에 매핑함.</summary>
  private sealed record AssetTable(Dictionary<string, string> Pfps, Dictionary<string, string> Namecards);
}
