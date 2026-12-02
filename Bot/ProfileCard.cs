using System.Globalization;
using Endfield;
using SkiaSharp;

// 인게임 개인 명함을 본뜬 PNG 이미지를 그림
public static class ProfileCard
{
  private const float Width = 500, Height = 384, Scale = 2;
  // 쇼케이스 오퍼레이터 줄이 있으면 캔버스를 이만큼 아래로 늘림 (칸 높이 166 + 아래 여백)
  private const float ShowcaseHeight = 168;
  // 레이아웃 좌표는 그대로 두고 캔버스를 옮겨서 여백을 맞춤 (왼쪽은 인디케이터가 가장자리 8px, 나머지는 20px)
  private const float ShiftX = -40, ShiftY = -30;

  private static readonly SKColor Teal = SKColor.Parse("#2EE6C8");
  private static readonly SKColor Lime = SKColor.Parse("#C8E63C");
  private static readonly SKColor Yellow = SKColor.Parse("#F2E230");
  private static readonly SKColor Gray = SKColor.Parse("#9AA5AE");
  private static readonly SKColor Panel = SKColor.Parse("#0E1418");

  // 폰트는 빌드 출력의 Fonts 폴더에서 한 번만 로드
  private static readonly SKTypeface Regular = LoadFont("NotoSansKR-Regular.ttf");
  private static readonly SKTypeface Bold = LoadFont("NotoSansKR-Bold.ttf");
  private static readonly SKTypeface Black = LoadFont("NotoSansKR-Black.ttf");

  // 텍스트 한 줄의 모양(폰트, 크기, 색, 정렬)을 한 덩어리로 묶음
  private sealed record TextStyle(SKTypeface Typeface, float Size, SKColor Color, SKTextAlign Align = SKTextAlign.Left);

  // static readonly 필드는 위에서부터 순서대로 초기화되므로 스타일은 반드시 폰트와 색 필드 아래에 둠
  private static readonly TextStyle AvatarInitialStyle = new(Black, 72, SKColors.White.WithAlpha(90), SKTextAlign.Center);
  private static readonly TextStyle NameStyle = new(Bold, 26, SKColors.White);
  private static readonly TextStyle TagStyle = new(Regular, 16, Gray);
  private static readonly TextStyle SignatureStyle = new(Regular, 13, Gray);
  private static readonly TextStyle UidStyle = new(Regular, 17, Gray);

  // 각성일 배지
  private static readonly TextStyle BadgeArrowStyle = new(Black, 12, Yellow);
  private static readonly TextStyle BadgeLabelStyle = new(Bold, 13, SKColors.White);
  private static readonly TextStyle BadgeDateStyle = new(Bold, 15, SKColors.Black, SKTextAlign.Center);

  // StatBar (권한 등급, 탐색 레벨)
  private static readonly TextStyle LabelStyle = new(Bold, 15, SKColors.White);
  private static readonly TextStyle StatValueStyle = new(Bold, 22, SKColors.White, SKTextAlign.Right);

  // StatCell (오퍼레이터, 무기, 파일)
  private static readonly TextStyle CellValueStyle = new(Black, 40, Teal);
  private static readonly TextStyle CellLabelStyle = new(Bold, 14, Teal);
  private static readonly TextStyle FooterStyle = new(Regular, 11, Gray, SKTextAlign.Right);

  // 쇼케이스 오퍼레이터 칸의 레벨
  private static readonly TextStyle SlotLvStyle = new(Bold, 11, Gray);
  private static readonly TextStyle SlotLevelStyle = new(Black, 18, SKColors.White, SKTextAlign.Right);

  /// <summary>빌드 출력의 Fonts 폴더에서 폰트 파일을 읽어 SKTypeface로 만듦.</summary>
  private static SKTypeface LoadFont(string file)
  {
    var path = Path.Combine(AppContext.BaseDirectory, "Fonts", file);
    return SKTypeface.FromFile(path)
      ?? throw new FileNotFoundException($"폰트 파일을 읽지 못함: {path}", path);
  }

  // avatar, background, 초상화는 PNG/WebP 등 인코딩된 이미지 바이트. 없으면 기본 배경과 이니셜로 그림
  // showcase는 전시 오퍼레이터(최대 4명). 비어 있으면 그 줄 없이 원래 크기로 그림
  public static MemoryStream Render(BusinessCard card, string uid, byte[]? avatar = null, byte[]? background = null,
    IReadOnlyList<(byte[]? Portrait, int Level)>? showcase = null)
  {
    var height = showcase is { Count: > 0 } ? Height + ShowcaseHeight : Height;
    using var surface = SKSurface.Create(new SKImageInfo((int)(Width * Scale), (int)(height * Scale)));
    var canvas = surface.Canvas;
    canvas.Scale(Scale);

    DrawBackground(canvas, background, height);
    canvas.Translate(ShiftX, ShiftY);

    // 아바타: 프로필 사진을 못 받았으면 이니셜로 대신함
    var avatarRect = new SKRect(70, 50, 210, 190);
    Bullet(canvas, new(48, 58));
    Fill(canvas, avatarRect, SKColor.Parse("#3A4650"));
    using (var avatarImage = Decode(avatar))
    {
      if (avatarImage is not null)
        DrawCover(canvas, avatarImage, avatarRect);
      else if (card.Name.Length > 0)
        Text(canvas, card.Name[..1], new(avatarRect.MidX, avatarRect.MidY + 26), AvatarInitialStyle);
    }
    using (var border = new SKPaint { Color = Lime, Style = SKPaintStyle.Stroke, StrokeWidth = 3, IsAntialias = true })
      canvas.DrawRect(avatarRect, border);

    // 이름 + 네 자리 태그(인게임처럼 이름 바로 뒤에 붙임), 서명
    Text(canvas, card.Name, new(236, 82), NameStyle);
    if (!string.IsNullOrEmpty(card.ShortId))
    {
      using var nameFont = new SKFont(NameStyle.Typeface, NameStyle.Size);
      Text(canvas, $"#{card.ShortId}", new(236 + nameFont.MeasureText(card.Name), 82), TagStyle);
    }
    if (!string.IsNullOrWhiteSpace(card.Signature))
      Text(canvas, card.Signature, new(236, 106), SignatureStyle);

    // 각성일 배지 (봇이 도는 PC의 로컬 시간 기준 날짜)
    var awakened = DateTimeOffset.FromUnixTimeSeconds(card.CreateTime).ToLocalTime();
    Fill(canvas, new SKRect(236, 128, 322, 150), SKColor.Parse("#111111"));
    Text(canvas, "▶▶", new(244, 144), BadgeArrowStyle);
    Text(canvas, "각성일", new(268, 144), BadgeLabelStyle);
    Fill(canvas, new SKRect(326, 128, 446, 150), SKColors.White);
    Text(canvas, awakened.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture), new(386, 145), BadgeDateStyle);

    // UID
    Text(canvas, uid, new(236, 182), UidStyle);

    // 권한 등급, 탐색 레벨
    Bullet(canvas, new(48, 228));
    StatBar(canvas, new(70, 214), "권한 등급", card.AdventureLevel);
    StatBar(canvas, new(70, 246), "탐색 레벨", card.WorldLevel);

    // 오퍼레이터, 무기, 파일
    if (card.Statistic is { } stat)
    {
      Bullet(canvas, new(48, 310));
      StatCell(canvas, 0, stat.CharNum, "오퍼레이터");
      StatCell(canvas, 1, stat.WeaponNum, "무기");
      StatCell(canvas, 2, stat.DocNum, "파일");
    }

    // 쇼케이스 오퍼레이터: 스탯 칸 아래에 같은 폭으로 4칸
    if (showcase is { Count: > 0 })
    {
      Bullet(canvas, new(48, 410));
      for (var i = 0; i < Math.Min(showcase.Count, 4); i++)
        ShowcaseSlot(canvas, i, showcase[i].Portrait, showcase[i].Level);
    }

    // Text(canvas, "Enka.Network · Perlica", new(Width - 20 - ShiftX, Height - 12 - ShiftY), FooterStyle);

    using var image = surface.Snapshot();
    using var data = image.Encode(SKEncodedImageFormat.Webp, 100);
    var stream = new MemoryStream();
    data.SaveTo(stream);
    stream.Position = 0;
    return stream;
  }

  /// <summary>카드 전체 배경을 그림. 명함 배경 이미지가 없으면 그라디언트와 사선 패턴으로 대신함.</summary>
  private static void DrawBackground(SKCanvas canvas, byte[]? background, float height)
  {
    // 명함 배경 이미지가 있으면 꽉 채워 그리고 글자가 읽히게 어둡게 덮음
    using (var image = Decode(background))
    {
      if (image is not null)
      {
        DrawCover(canvas, image, new SKRect(0, 0, Width, height));
        Fill(canvas, new SKRect(0, 0, Width, height), SKColors.Black.WithAlpha(150));
        return;
      }
    }

    using (var gradient = new SKPaint
    {
      Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(Width, height),
        [SKColor.Parse("#1A222B"), SKColor.Parse("#2B3944"), SKColor.Parse("#1E2A33")], SKShaderTileMode.Clamp)
    })
      canvas.DrawRect(0, 0, Width, height, gradient);

    // 사선 패턴
    using var line = new SKPaint { Color = SKColors.White.WithAlpha(10), StrokeWidth = 1, IsAntialias = true };
    for (float x = -height; x < Width; x += 14)
      canvas.DrawLine(x, height, x + height, 0, line);
  }

  /// <summary>라벨과 값을 한 줄로 보여주는 가로 막대(권한 등급, 탐색 레벨)를 그림. origin은 막대의 왼쪽 위.</summary>
  private static void StatBar(SKCanvas canvas, SKPoint origin, string label, int value)
  {
    Fill(canvas, SKRect.Create(origin, new SKSize(280, 26)), Panel.WithAlpha(200));
    Text(canvas, label, origin + new SKPoint(14, 19), LabelStyle);
    Text(canvas, value.ToString(), origin + new SKPoint(270, 21), StatValueStyle);
  }

  /// <summary>보유 현황 칸 하나(오퍼레이터, 무기, 파일)를 index 순서대로 가로 배치해 그림.</summary>
  private static void StatCell(SKCanvas canvas, int index, int value, string label)
  {
    var origin = new SKPoint(70 + index * 152, 296);
    Fill(canvas, SKRect.Create(origin, new SKSize(146, 80)), Panel.WithAlpha(170));
    Text(canvas, value.ToString(), origin + new SKPoint(12, 48), CellValueStyle);
    Fill(canvas, SKRect.Create(origin + new SKPoint(12, 64), new SKSize(4, 4)), Teal);
    Text(canvas, label, origin + new SKPoint(20, 71), CellLabelStyle);
  }

  /// <summary>쇼케이스 오퍼레이터 칸 하나를 index 순서대로 가로 배치해 그림. 초상화 아래 띠에 레벨을 표시함.</summary>
  private static void ShowcaseSlot(SKCanvas canvas, int index, byte[]? portrait, int level)
  {
    const float slotWidth = (450 - 3 * 8) / 4f, slotHeight = 166, barHeight = 24;
    var slot = SKRect.Create(70 + index * (slotWidth + 8), 396, slotWidth, slotHeight);
    var art = new SKRect(slot.Left, slot.Top, slot.Right, slot.Bottom - barHeight);

    // Skland 카드 이미지(456x564)는 칸과 비율이 거의 같아서 좌우만 살짝 잘림
    Fill(canvas, art, SKColor.Parse("#3A4650"));
    using (var image = Decode(portrait))
      if (image is not null)
        DrawCover(canvas, image, art);

    Fill(canvas, new SKRect(slot.Left, art.Bottom, slot.Right, slot.Bottom), Panel);
    Text(canvas, "Lv", new(slot.Left + 8, slot.Bottom - 7), SlotLvStyle);
    Text(canvas, level.ToString(), new(slot.Right - 8, slot.Bottom - 6), SlotLevelStyle);
  }

  /// <summary>인코딩된 이미지 바이트를 SKImage로 디코딩함. 바이트가 없거나 디코딩에 실패하면 null.</summary>
  private static SKImage? Decode(byte[]? bytes) => bytes is null ? null : SKImage.FromEncodedData(bytes);

  // 비율을 유지하면서 dest를 꽉 채우고 넘치는 부분은 잘라냄
  private static void DrawCover(SKCanvas canvas, SKImage image, SKRect dest)
  {
    var scale = Math.Max(dest.Width / image.Width, dest.Height / image.Height);
    var width = image.Width * scale;
    var height = image.Height * scale;
    var target = new SKRect(dest.MidX - width / 2, dest.MidY - height / 2, dest.MidX + width / 2, dest.MidY + height / 2);

    canvas.Save();
    canvas.ClipRect(dest);
    canvas.DrawImage(image, target, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
    canvas.Restore();
  }

  // 정보 블록 왼쪽의 청록색 인디케이터. 블록 시작(x=70)과 12px 간격. origin은 인디케이터의 왼쪽 끝, 세로 기준선
  private static void Bullet(SKCanvas canvas, SKPoint origin) =>
    Fill(canvas, SKRect.Create(origin + new SKPoint(0, -4), new SKSize(10, 6)), Teal);

  /// <summary>사각형 영역을 단색으로 채움.</summary>
  private static void Fill(SKCanvas canvas, SKRect rect, SKColor color)
  {
    using var paint = new SKPaint { Color = color, IsAntialias = true };
    canvas.DrawRect(rect, paint);
  }

  /// <summary>style에 정한 폰트, 크기, 색, 정렬로 텍스트 한 줄을 그림. at.Y는 글자 기준선.</summary>
  private static void Text(SKCanvas canvas, string text, SKPoint at, TextStyle style)
  {
    using var font = new SKFont(style.Typeface, style.Size) { Edging = SKFontEdging.SubpixelAntialias };
    using var paint = new SKPaint { Color = style.Color, IsAntialias = true };
    canvas.DrawText(text, at, style.Align, font, paint);
  }
}
