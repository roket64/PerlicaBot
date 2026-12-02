using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Serilog;

namespace Endfield;

// Data/asset.json(Enka store/ef 매핑 + Skland 카드 이미지 URL)으로 ID를 이미지로 바꿔줌.
// 테이블은 DLL에 포함된 리소스라 네트워크를 안 쓰고, 이미지만 표에 적힌 URL(enka.network, Skland CDN)에서 받아 메모리와 디스크에 캐시함.
public sealed class AssetData(HttpClient http)
{
  private static readonly AssetTable Assets = LoadAssets();

  private readonly Dictionary<string, byte[]> images = [];

  // 받은 이미지를 저장하는 디스크 캐시 (Windows: %LOCALAPPDATA%\PerlicaBot\images)
  private static readonly string CacheDir =
    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PerlicaBot", "images");

  // 프로필 사진 (BusinessCard.UserAvatarId)
  public Task<byte[]?> GetAvatarAsync(int id, CancellationToken ct = default) => GetIconAsync(Assets.Pfps, id.ToString(), ct);

  // 명함 배경 (BusinessCard.BusinessCardTopicId)
  public Task<byte[]?> GetNamecardAsync(int id, CancellationToken ct = default) => GetIconAsync(Assets.Namecards, id.ToString(), ct);

  // 오퍼레이터 초상화 (CharData.TemplateId). Skland CDN의 인게임 카드 이미지(456x564 PNG)
  // 관리자는 templateId가 성별 공통(38, chr_9000_endmin)이고 실제 모습은 variantId(chr_0002_endminm/chr_0003_endminf)로 와서,
  // variantId가 있으면 그걸로 먼저 찾고 없을 때만 templateId로 찾음
  public Task<byte[]?> GetCharPortraitAsync(int templateId, string? variantId = null, CancellationToken ct = default) =>
    variantId is not null && Assets.CharVariants.ContainsKey(variantId)
      ? GetIconAsync(Assets.CharVariants, variantId, ct) // Endmin, query 'CharVariants'
      : GetIconAsync(Assets.Chars, templateId.ToString(), ct); // otherwise, query 'Chars'

  // 테이블에 없는 ID(새 패치)거나 이미지를 못 받으면 null
  private async Task<byte[]?> GetIconAsync(Dictionary<string, string> table, string key, CancellationToken ct)
  {
    if (!table.TryGetValue(key, out var url))
    {
      // 새 패치로 생긴 ID일 가능성이 큼. asset.json을 다시 만들어야 한다는 신호
      Log.Information("asset.json에 없는 이미지 ID {Key}", key);
      return null;
    }

    try
    {
      return await DownloadImageAsync(url, ct);
    }
    catch (Exception e)
    when (e is HttpRequestException or IOException)
    {
      // 다운로드 실패나 디스크 캐시 읽기/쓰기 실패면 이미지 없이 그리게 함
      Log.Error(e, "이미지를 가져오지 못함 Key={Key} Url={Url}", key, url);
      return null;
    }
  }

  /// <summary>이미지를 바이트로 반환함. 메모리 → 디스크 캐시 → 네트워크 순서로 찾고, 받은 건 둘 다에 저장함.</summary>
  private async Task<byte[]> DownloadImageAsync(string url, CancellationToken ct)
  {
    lock (images)
      if (images.TryGetValue(url, out var cached))
      {
        Log.Verbose("이미지 메모리 캐시 사용 {Url}", url);
        return cached;
      }

    // 파일 이름은 URL의 SHA-256 앞 8자리. 같은 URL이면 봇을 껐다 켜도 같은 파일을 씀
    var name = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..8] + Path.GetExtension(new Uri(url).AbsolutePath);
    var file = Path.Combine(CacheDir, name);

    byte[] bytes;
    if (File.Exists(file))
    {
      bytes = await File.ReadAllBytesAsync(file, ct);
      Log.Verbose("이미지 디스크 캐시 사용 {Url} -> {File}", url, file);
    }
    else
    {
      bytes = await http.GetByteArrayAsync(url, ct);
      Log.Verbose("이미지 다운로드 {Url} {Bytes}바이트", url, bytes.Length);
      // 같은 이미지를 동시에 받아도 반쯤 쓴 파일이 보이지 않게 임시 파일에 쓰고 옮김
      Directory.CreateDirectory(CacheDir);
      var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
      await File.WriteAllBytesAsync(temp, bytes, ct);
      File.Move(temp, file, overwrite: true);
    }

    lock (images)
      images[url] = bytes;
    return bytes;
  }

  /// <summary>DLL에 포함된 asset.json 리소스를 읽어 ID→URL 테이블로 역직렬화함.</summary>
  private static AssetTable LoadAssets()
  {
    using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Endfield.asset.json")
      ?? throw new InvalidOperationException("Endfield.asset.json 리소스가 없음");
    return JsonSerializer.Deserialize<AssetTable>(stream, new JsonSerializerOptions(JsonSerializerDefaults.Web))
      ?? throw new InvalidOperationException("asset.json을 읽지 못함");
  }

  /// <summary>asset.json의 구조. 각 테이블은 ID 문자열을 이미지 전체 URL에 매핑함.</summary>
  /// <param name="CharVariants">variantId(예: chr_0003_endminf) → 초상화. 현재는 관리자 남/여만 있음.</param>
  private sealed record AssetTable(
    Dictionary<string, string> Pfps,
    Dictionary<string, string> Namecards,
    Dictionary<string, string> Chars,
    Dictionary<string, string> CharVariants);
}
