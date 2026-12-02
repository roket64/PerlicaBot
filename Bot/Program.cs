using Discord;
using Discord.WebSocket;
using Endfield;

/// <summary>봇 진입점. 디스코드 연결과 /uid 명령 처리를 맡음.</summary>
class Program
{
  // 핸들러 메서드들이 같이 쓰는 객체. static readonly 필드는 위에서부터 순서대로 초기화되므로 Http가 EndfieldApi, GameData보다 위에 있어야 함
  private static readonly DiscordSocketClient Client = new(new DiscordSocketConfig
  {
    GatewayIntents = GatewayIntents.Guilds,
    UseInteractionSnowflakeDate = false,
  });

  private static readonly HttpClient Http = CreateHttp();
  private static readonly EndfieldClient EndfieldApi = new(Http);
  private static readonly AssetData GameData = new(Http);

  // 사용자별 쿨다운: 마지막으로 /uid를 통과한 시각
  private static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(10);
  private static readonly Dictionary<ulong, DateTimeOffset> LastUsed = [];

  // LastUsed를 읽고 쓸 때 잡는 Lock
  private static readonly Lock CooldownLock = new();

  // 동시에 조회+렌더를 돌리는 최대 개수. 자리가 없으면 최대 10초 기다림
  private static readonly SemaphoreSlim Gate = new(4);

  /// <summary>토큰을 읽고 이벤트 핸들러를 붙인 뒤 디스코드에 접속해 종료 없이 대기함.</summary>
  public static async Task Main()
  {
    var token = GetToken();
    if (token is null)
      return;

    // 핸들러는 LoginAsync/StartAsync 전에 붙여야 Ready, Log를 놓치지 않음
    Client.Log += OnLog;
    Client.Ready += OnReady;
    Client.SlashCommandExecuted += OnSlashCommand;

    await Client.LoginAsync(TokenType.Bot, token);
    await Client.StartAsync();
    await Task.Delay(-1);
  }

  /// <summary>Enka 호출용 HttpClient를 만듦. 기본 주소와 User-Agent를 설정함.</summary>
  private static HttpClient CreateHttp()
  {
    var http = new HttpClient { BaseAddress = new Uri("https://enka.network/api/") };
    http.DefaultRequestHeaders.UserAgent.ParseAdd("Perlica/0.1");
    return http;
  }

  /// <summary>라이브러리 로그를 콘솔에 출력함.</summary>
  private static Task OnLog(LogMessage message)
  {
    Console.WriteLine(message);
    return Task.CompletedTask;
  }

  /// <summary>접속이 끝나면 /uid 슬래시 명령을 전역으로 등록함.</summary>
  private static async Task OnReady()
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
    await Client.BulkOverwriteGlobalApplicationCommandsAsync([uid]);
  }

  /// <summary>/uid 명령을 처리함. 쿨다운 검사 후 프로필을 조회해 명함 이미지로 답함.</summary>
  private static async Task OnSlashCommand(SocketSlashCommand command)
  {
    if (command.CommandName != "uid")
      return;

    // 유저 개인의 쿨다운 검사
    var now = DateTimeOffset.UtcNow;
    DateTimeOffset? retryAt = null;

    lock (CooldownLock)
    {
      if (LastUsed.TryGetValue(command.User.Id, out var last) && now - last < Cooldown)
        retryAt = last + Cooldown;
      else
        LastUsed[command.User.Id] = now;
    }

    if (retryAt is not null)
    {
      await command.RespondAsync(embed: ErrorEmbed.Cooldown(retryAt.Value), ephemeral: true);
      return;
    }

    var uid = command.Data.Options.First(opt => opt.Name == "uid").Value.ToString()!.Trim();

    // 핸들러가 끝날 때까지 게이트웨이가 멈추므로 오래 걸리는 부분은 떼어냄 (DiscordEvents.md 1.2)
    _ = Task.Run(async () =>
    {
      // Task.Run 안의 예외는 라이브러리가 안 잡아주니까 마지막 안전망 (defer 실패, catch 안 followup 실패 등)
      try
      {
        // Enka 응답이 디스코드 3초 제한을 넘길 수 있어서 먼저 defer. UID 정보는 본인에게만 보이게 ephemeral
        await command.DeferAsync(ephemeral: true);
        try
        {
          // 자리가 없으면 최대 10초 기다리고, 그래도 없으면 바쁘다고 안내
          if (!await Gate.WaitAsync(TimeSpan.FromSeconds(10)))
          {
            await command.FollowupAsync(embed: ErrorEmbed.Busy(), ephemeral: true);
            return;
          }
          try
          {
            var profile = await EndfieldApi.GetPlayerAsync(uid);
            var card = profile.PlayerInfo?.BusinessCard;
            if (card is null)
            {
              await command.FollowupAsync($"UID {profile.Uid}의 명함 정보를 불러올 수 없음", ephemeral: true);
              return;
            }

            var avatar = await GameData.GetAvatarAsync(card.UserAvatarId);
            var background = await GameData.GetNamecardAsync(card.BusinessCardTopicId);
            var showcase = new List<(byte[]? Portrait, int Level)>();
            foreach (var c in profile.PlayerInfo?.CharData ?? [])
              showcase.Add((await GameData.GetCharPortraitAsync(c.TemplateId, c.VariantId), c.Level));
            using var image = ProfileCard.Render(card, profile.Uid, avatar, background, showcase);
            using var attachment = new FileAttachment(image, "card.webp");
            await command.FollowupWithFileAsync(attachment, ephemeral: true);
          }
          finally
          {
            // 예외가 나도 자리는 반드시 돌려줌
            Gate.Release();
          }
        }
        catch (EnkaException e)
        {
          await command.FollowupAsync(embed: ErrorEmbed.FromEnka(e), ephemeral: true);
        }
        catch (ArgumentException)
        {
          await command.FollowupAsync(embed: ErrorEmbed.InvalidUid(), ephemeral: true);
        }
        catch (Exception e)
        when (e is HttpRequestException or TaskCanceledException)
        {
          await command.FollowupAsync(embed: ErrorEmbed.Connection(), ephemeral: true);
        }
        catch (Exception)
        {
          await command.FollowupAsync(embed: ErrorEmbed.Unknown(), ephemeral: true);
        }
      }
      catch (Exception e)
      {
        Console.WriteLine($"/uid 처리 실패: {e}");
      }
    });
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