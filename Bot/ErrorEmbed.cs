using Discord;
using Endfield;

/// <summary>/uid 처리 중 오류가 났을 때 사용자에게 보낼 임베드를 구성함.</summary>
public static class ErrorEmbed
{
  // #E5484D
  private static readonly Color ErrorColor = new(0xE5484D);

  /// <summary>Enka가 실패 상태 코드를 돌려줬을 때의 임베드. 상태 코드별로 안내 문구를 고름.</summary>
  public static Embed FromEnka(EnkaException e)
  {
    // e.Message("Invalid UID Format" 등)는 로그용으로 두고, 사용자 문구는 여기서 따로 정함
    var description = (int)e.Status switch
    {
      400 => "UID 형식이 올바르지 않아요.",
      404 => "해당 UID의 플레이어를 찾을 수 없어요.",
      424 => "게임 점검 중이라 조회할 수 없어요.",
      429 => "요청이 너무 많아요. 잠시 후 다시 시도해 주세요.",
      _ => "Enka 서버에서 오류가 발생했어요. 잠시 후 다시 시도해 주세요.",
    };
    // 문의 들어왔을 때 원인을 바로 알 수 있게 상태 코드는 footer에 작게 남김
    return Build("조회 실패", description, $"({(int)e.Status})");
  }

  /// <summary>UID에 숫자 외의 문자가 들어 있을 때의 임베드.</summary>
  public static Embed InvalidUid() => Build("조회 실패", "UID는 숫자만 입력할 수 있어요.");

  /// <summary>Enka에 연결하지 못했거나 응답이 시간 안에 오지 않았을 때의 임베드.</summary>
  public static Embed Connection() =>
    Build("연결 실패", "Enka 서버에 연결하지 못했어요. 잠시 후 다시 시도해 주세요.");

  /// <summary>예상하지 못한 오류일 때의 임베드. 오류 내용은 담지 않음.</summary>
  public static Embed Unknown() => Build("오류", "처리 중 오류가 발생했어요.");

  /// <summary>쿨다운 중일 때의 임베드. 디스코드 상대 시간 표기(<t:..:R>)라 클라이언트에서 "8초 후"처럼 줄어들며 보임.</summary>
  public static Embed Cooldown(DateTimeOffset retryAt) =>
    Build("잠시만요", $"<t:{retryAt.ToUnixTimeSeconds()}:R>에 다시 사용할 수 있어요.");

  /// <summary>동시 실행 자리가 끝내 안 났을 때의 임베드.</summary>
  public static Embed Busy() => Build("조회 지연", "지금 요청이 몰려 있어요. 잠시 후 다시 시도해 주세요.");

  /// <summary>제목, 설명, footer로 오류 임베드 하나를 만듦. footer가 null이면 생략함.</summary>
  private static Embed Build(string title, string description, string? footer = null)
  {
    var builder = new EmbedBuilder()
      .WithColor(ErrorColor)
      .WithTitle(title)
      .WithDescription(description);
    if (footer is not null)
      builder.WithFooter(footer);
    return builder.Build();
  }
}