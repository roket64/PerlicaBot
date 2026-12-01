using Discord;
using Endfield;

/// <summary>명함 정보를 디스코드 임베드로 구성함. 이미지 응답으로 바뀐 뒤로는 사용하지 않음.</summary>
public static class ProfileEmbed
{
  // #c8e63c
  private static readonly Color CardColor = new(0xC8E63C);
  private const string Blank = "\u200b";

  /// <summary>Enka 프로필로 명함 임베드를 만듦. 명함 정보가 없으면 안내 문구만 담은 임베드를 반환함.</summary>
  public static Embed Build(EnkaProfile profile)
  {
    var card = profile.PlayerInfo?.BusinessCard;
    if (card is null)
      return new EmbedBuilder()
        .WithColor(CardColor)
        .WithDescription($"UID {profile.Uid}의 명함 정보를 불러올 수 없음")
        .Build();

    var name = $"{card.Name}";
    var info = $"**▶▶ 각성일** <t:{card.CreateTime}:d>\n**UID** `{profile.Uid}`";
    var description = string.IsNullOrWhiteSpace(card.Signature) ?
      $"# {name}\n{info}" : $"# {name}\n${card.Signature}\n\n{info}";

    var builder = new EmbedBuilder()
      .WithColor(CardColor)
      .WithDescription(description)
      .AddField(name: "권한 등급", value: $"**{card.AdventureLevel}**", inline: true)
      .AddField(name: "탐색 레벨", value: $"**{card.WorldLevel}**", inline: true)
      .AddField(name: Blank, value: Blank, inline: true)
      .WithFooter($"Enka.Network · {profile.Ttl}초 후 갱신 가능");

    if (card.Statistic is { } stat)
      builder
        .AddField(name: "오퍼레이터", value: $"**{stat.CharNum}**", inline: true)
        .AddField(name: "무기", value: $"**{stat.WeaponNum}**", inline: true)
        .AddField(name: "파일", value: $"**{stat.DocNum}**", inline: true);

    return builder.Build();
  }
}
