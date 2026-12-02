using Discord;
using Discord.WebSocket;
using Endfield;

/// <summary>봇 진입점. 디스코드 연결과 /uid 명령 처리를 맡음.</summary>
class Program
{
  /// <summary>토큰을 읽고 클라이언트와 이벤트 핸들러를 구성한 뒤 디스코드에 접속해 종료 없이 대기함.</summary>
  public static async Task Main()
  {
    var token = GetToken();
    if (token is null)
      return;

    var client = new DiscordSocketClient(new DiscordSocketConfig
    {
      GatewayIntents = GatewayIntents.Guilds,
      UseInteractionSnowflakeDate = false,
    });
    client.Log += m => { Console.WriteLine(m); return Task.CompletedTask; };

    client.Ready += async () =>
    {
      var uid = new SlashCommandBuilder()
        .WithName("uid")
        .WithDescription("UID로 엔드필드 플레이어 정보를 조회합니다.")
        .AddOption(
          name: "uid",
          type: ApplicationCommandOptionType.String,
          description: "조회할 UID",
          isRequired: true)
        .Build();
      await client.BulkOverwriteGlobalApplicationCommandsAsync([uid]);
    };

    var http = new HttpClient { BaseAddress = new Uri("https://enka.network/api/") };
    http.DefaultRequestHeaders.UserAgent.ParseAdd("Perlica/0.1");
    var endfield = new EndfieldClient(http);
    var gameData = new EnkaGameData(http);

    client.SlashCommandExecuted += async command =>
    {
      if (command.CommandName != "uid")
        return;

      var uid = command.Data.Options.First(opt => opt.Name == "uid").Value.ToString()!.Trim();

      // Enka 응답이 디스코드 3초 제한을 넘길 수 있어서 먼저 defer. UID 정보는 본인에게만 보이게 ephemeral
      await command.DeferAsync(ephemeral: true);
      try
      {
        var profile = await endfield.GetPlayerAsync(uid);
        var card = profile.PlayerInfo?.BusinessCard;
        if (card is null)
        {
          await command.FollowupAsync($"UID {profile.Uid}의 명함 정보를 불러올 수 없음", ephemeral: true);
          return;
        }

        var avatar = await gameData.GetAvatarAsync(card.UserAvatarId);
        var background = await gameData.GetNamecardAsync(card.BusinessCardTopicId);
        using var image = ProfileCard.Render(card, profile.Uid, avatar, background);
        using var attachment = new FileAttachment(image, "card.webp");
        await command.FollowupWithFileAsync(attachment, ephemeral: true);
      }
      catch (Exception e)
      // when (e is EnkaException or ArgumentException or HttpRequestException)
      {
        await command.FollowupAsync(e.Message, ephemeral: true);
      }
    };

    await client.LoginAsync(TokenType.Bot, token);
    await client.StartAsync();
    await Task.Delay(-1);
  }

  /// <summary>.env에서 DISCORD_BOT 토큰을 읽음. 파일이나 값이 없으면 오류를 출력하고 null을 반환함.</summary>
  static string? GetToken()
  {
    try
    {
      DotNetEnv.Env.TraversePath().Load();
    }
    catch (Exception e)
    {
      Console.Error.WriteLine($".env 파일을 읽지 못함: {e.Message}");
      return null;
    }

    var token = Environment.GetEnvironmentVariable("DISCORD_BOT");
    if (string.IsNullOrWhiteSpace(token))
    {
      Console.Error.WriteLine("DISCORD_BOT 값이 없음: .env 파일이 없거나 키가 비어 있음");
      return null;
    }

    return token;
  }
}