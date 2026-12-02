using System.Diagnostics;
using Discord;
using Discord.WebSocket;
using Endfield;
using Serilog;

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
    // 로거는 다른 무엇보다 먼저 초기화함. 콘솔과 logs/bot-yyyyMMdd.log 파일(하루 단위로 새 파일)에 같이 기록함
    Log.Logger = new LoggerConfiguration()
      .MinimumLevel.Verbose()
      .WriteTo.Console()
      .WriteTo.File("logs/bot-.log", rollingInterval: RollingInterval.Day)
      .CreateLogger();

    var token = GetToken();
    if (token is null)
      return;

    // 핸들러는 LoginAsync/StartAsync 전에 붙여야 Ready, Log를 놓치지 않음
    Client.Log += OnLog;
    Client.Ready += OnReady;
    Client.SlashCommandExecuted += OnSlashCommand;

    try
    {
      await Client.LoginAsync(TokenType.Bot, token);
      await Client.StartAsync();
      await Task.Delay(-1);
    }
    catch (Exception e)
    {
      Log.Error(e, "봇 실행 실패");
    }
    finally
    {
      Log.CloseAndFlush();
    }
  }

  /// <summary>Enka 호출용 HttpClient를 만듦. 기본 주소와 User-Agent를 설정함.</summary>
  private static HttpClient CreateHttp()
  {
    var http = new HttpClient { BaseAddress = new Uri("https://enka.network/api/") };
    http.DefaultRequestHeaders.UserAgent.ParseAdd("Perlica/0.1");
    return http;
  }

  /// <summary>라이브러리 로그를 Serilog로 넘김. Critical/Error는 Error, Warning/Info는 Information, Verbose/Debug는 Verbose.</summary>
  private static Task OnLog(LogMessage message)
  {
    var level = message.Severity switch
    {
      LogSeverity.Critical or LogSeverity.Error => Serilog.Events.LogEventLevel.Error,
      LogSeverity.Warning or LogSeverity.Info => Serilog.Events.LogEventLevel.Information,
      _ => Serilog.Events.LogEventLevel.Verbose,
    };
    Log.Write(level, message.Exception, "[{Source}] {Message}", message.Source, message.Message);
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
    Log.Information("{User}로 접속 완료, 슬래시 명령 {Count}개 등록", Client.CurrentUser, 1);
  }

  /// <summary>/uid 명령을 처리함. 쿨다운 검사 후 프로필을 조회해 명함 이미지로 답함.</summary>
  private static async Task OnSlashCommand(SocketSlashCommand command)
  {
    if (command.CommandName != "uid")
    {
      Log.Verbose("처리 안 하는 명령 무시 {Command}", command.CommandName);
      return;
    }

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
      Log.Information("쿨다운 거절 User={UserId} RetryAt={RetryAt}", command.User.Id, retryAt);
      await command.RespondAsync(embed: ErrorEmbed.Cooldown(retryAt.Value), ephemeral: true);
      return;
    }

    var uid = command.Data.Options.First(opt => opt.Name == "uid").Value.ToString()!.Trim();
    Log.Information("/uid 요청 User={UserId} Guild={GuildId} UID={Uid}", command.User.Id, command.GuildId, uid);

    // 핸들러가 끝날 때까지 게이트웨이가 멈추므로 오래 걸리는 부분은 떼어냄 (DiscordEvents.md 1.2)
    _ = Task.Run(async () =>
    {
      var sw = Stopwatch.StartNew();
      // Task.Run 안의 예외는 라이브러리가 안 잡아주니까 마지막 안전망 (defer 실패, catch 안 followup 실패 등)
      try
      {
        // Enka 응답이 디스코드 3초 제한을 넘길 수 있어서 먼저 defer. UID 정보는 본인에게만 보이게 ephemeral
        await command.DeferAsync(ephemeral: true);
        Log.Verbose("defer 완료 UID={Uid}", uid);
        try
        {
          // 자리가 없으면 최대 10초 기다리고, 그래도 없으면 바쁘다고 안내
          if (!await Gate.WaitAsync(TimeSpan.FromSeconds(10)))
          {
            Log.Information("처리 자리 없음 UID={Uid}", uid);
            await command.FollowupAsync(embed: ErrorEmbed.Busy(), ephemeral: true);
            return;
          }
          Log.Verbose("처리 자리 획득 UID={Uid} 남은 자리={Free}", uid, Gate.CurrentCount);
          try
          {
            var profile = await EndfieldApi.GetPlayerAsync(uid);
            Log.Verbose("프로필 수신 UID={Uid} Ttl={Ttl}", profile.Uid, profile.Ttl);
            var card = profile.PlayerInfo?.BusinessCard;
            if (card is null)
            {
              Log.Information("명함 정보 없음 UID={Uid}", profile.Uid);
              await command.FollowupAsync($"UID {profile.Uid}의 명함 정보를 불러올 수 없음", ephemeral: true);
              return;
            }

            var avatar = await GameData.GetAvatarAsync(card.UserAvatarId);
            var background = await GameData.GetNamecardAsync(card.BusinessCardTopicId);
            Log.Verbose("이미지 Avatar={AvatarId}:{AvatarOk} Namecard={TopicId}:{BgOk}",
              card.UserAvatarId, avatar is not null, card.BusinessCardTopicId, background is not null);
            var showcase = new List<(byte[]? Portrait, int Level)>();
            foreach (var c in profile.PlayerInfo?.CharData ?? [])
            {
              var portrait = await GameData.GetCharPortraitAsync(c.TemplateId, c.VariantId);
              Log.Verbose("초상화 Template={TemplateId} Variant={VariantId} Ok={Ok}", c.TemplateId, c.VariantId, portrait is not null);
              showcase.Add((portrait, c.Level));
            }
            using var image = ProfileCard.Render(card, profile.Uid, avatar, background, showcase);
            Log.Verbose("렌더 완료 UID={Uid} {Bytes}바이트", uid, image.Length);
            using var attachment = new FileAttachment(image, "card.webp");
            await command.FollowupWithFileAsync(attachment, ephemeral: true);
            Log.Information("/uid 응답 완료 UID={Uid} {Elapsed}ms", uid, sw.ElapsedMilliseconds);
          }
          finally
          {
            // 예외가 나도 자리는 반드시 돌려줌
            Gate.Release();
            Log.Verbose("처리 자리 반납 UID={Uid}", uid);
          }
        }
        catch (EnkaException e)
        {
          // 400/404/424는 사용자 입력이나 점검 문제라 Information, 나머지는 Error
          if ((int)e.Status is 400 or 404 or 424)
            Log.Information("Enka 조회 실패 UID={Uid} Status={Status}", uid, (int)e.Status);
          else
            Log.Error(e, "Enka 오류 UID={Uid} Status={Status}", uid, (int)e.Status);
          await command.FollowupAsync(embed: ErrorEmbed.FromEnka(e), ephemeral: true);
        }
        catch (ArgumentException)
        {
          Log.Information("잘못된 UID 입력 {Uid}", uid);
          await command.FollowupAsync(embed: ErrorEmbed.InvalidUid(), ephemeral: true);
        }
        catch (Exception e)
        when (e is HttpRequestException or TaskCanceledException)
        {
          Log.Error(e, "Enka 연결 실패 UID={Uid}", uid);
          await command.FollowupAsync(embed: ErrorEmbed.Connection(), ephemeral: true);
        }
        catch (Exception e)
        {
          Log.Error(e, "/uid 처리 중 예상 못 한 오류 UID={Uid}", uid);
          await command.FollowupAsync(embed: ErrorEmbed.Unknown(), ephemeral: true);
        }
      }
      catch (Exception e)
      {
        Log.Error(e, "/uid 응답 실패 UID={Uid}", uid);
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
      Log.Error(e, ".env 파일을 읽지 못함");
      return null;
    }

    var token = Environment.GetEnvironmentVariable("DISCORD_BOT");
    if (string.IsNullOrWhiteSpace(token))
    {
      Log.Error("DISCORD_BOT 값이 없음: .env 파일이 없거나 키가 비어 있음");
      return null;
    }

    return token;
  }
}