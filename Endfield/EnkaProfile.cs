namespace Endfield;

// Enka /api/ef/uid/{uid} 응답. 필드 구조는 enkanetwork-go의 엔드필드 모델 기준이고, 여기 없는 필드는 무시됨.
// 의미는 akef(Python)의 해석과 SKPORT API 문서를 근거로 달았고, 확인 못 한 건 (추정)으로 표시함.

/// <summary>최상위 응답.</summary>
/// <param name="Uid">조회한 게임 UID. 인게임 프로필에 나오는 그 번호.</param>
/// <param name="Region">서버 지역 문자열 (예: "asia"). 값 목록은 미확인.</param>
/// <param name="Ttl">다음 갱신까지 남은 초. 이 시간 동안은 Enka가 캐시된 같은 데이터를 돌려줌.</param>
/// <param name="PlayerInfo">플레이어 정보. 비공개거나 데이터가 없으면 null일 수 있음 (추정).</param>
public sealed record EnkaProfile(string Uid, string? Region, int Ttl, PlayerInfo? PlayerInfo);

/// <summary>게임에서 공개된 플레이어 정보.</summary>
/// <param name="BusinessCard">인게임 프로필 카드(명함) 정보.</param>
/// <param name="CharData">프로필에 전시한 오퍼레이터의 상세 빌드. 최대 4명이고, 전시를 안 했으면 비어 있음.</param>
public sealed record PlayerInfo(BusinessCard? BusinessCard, IReadOnlyList<CharData>? CharData);

/// <summary>인게임 프로필 카드(명함).</summary>
/// <param name="Name">플레이어 닉네임.</param>
/// <param name="ShortId">닉네임 바로 뒤에 붙는 네 자리 태그 (예: Selmer#0394의 "0394"). 앞자리 0이 있어서 문자열.</param>
/// <param name="Signature">프로필 자기소개(서명) 문구.</param>
/// <param name="AdventureLevel">권한 등급(Authority Level). 계정 레벨에 해당.</param>
/// <param name="WorldLevel">탐색 레벨(World Level). 필드 적 레벨과 보상 수준을 정하는 단계.</param>
/// <param name="CreateTime">계정 생성 시각, Unix 초 단위. 인게임 "깨어난 날"에 해당 (추정).</param>
/// <param name="Statistic">보유 현황 통계.</param>
/// <param name="CharList">프로필 카드에 표시되는 오퍼레이터 목록 (CharData보다 정보가 적은 요약본).</param>
/// <param name="UserAvatarId">프로필 사진 ID. Enka store/ef/pfps.json의 키.</param>
/// <param name="BusinessCardTopicId">명함 배경 ID. Enka store/ef/namecards.json의 키.</param>
public sealed record BusinessCard(
  string Name,
  string ShortId,
  string Signature,
  int AdventureLevel,
  int WorldLevel,
  long CreateTime,
  Statistic? Statistic,
  IReadOnlyList<CharListEntry>? CharList,
  int UserAvatarId,
  int BusinessCardTopicId);

/// <summary>보유 현황 통계.</summary>
/// <param name="CharNum">보유 오퍼레이터 수.</param>
/// <param name="WeaponNum">보유 무기 수.</param>
/// <param name="DocNum">수집한 문서(파일) 수.</param>
public sealed record Statistic(int CharNum, int WeaponNum, int DocNum);

/// <summary>프로필 카드의 오퍼레이터 요약.</summary>
/// <param name="TemplateId">오퍼레이터 문자열 ID (예: "chr_xxxx" 형태). 이름/이미지는 게임 테이블로 매핑해야 함.</param>
/// <param name="Level">오퍼레이터 레벨.</param>
/// <param name="PotentialLevel">잠재 단계 (0~5). 같은 오퍼레이터 중복 획득으로 올라감.</param>
public sealed record CharListEntry(string TemplateId, int Level, int PotentialLevel);

/// <summary>전시 오퍼레이터의 상세 빌드.</summary>
/// <param name="TemplateId">오퍼레이터 숫자 ID. CharListEntry의 문자열 ID와 형식이 다르니 주의.</param>
/// <param name="Level">오퍼레이터 레벨.</param>
/// <param name="PotentialLevel">잠재 단계 (0~5).</param>
/// <param name="Weapon">장착 무기. 없으면 null.</param>
/// <param name="SkillInfo">스킬 레벨 정보.</param>
/// <param name="VariantId">같은 오퍼레이터의 외형 구분 문자열 ID. 관리자(TemplateId 38)만 "chr_0002_endminm"(남)/"chr_0003_endminf"(여)로 오고, 나머지는 null.</param>
public sealed record CharData(int TemplateId, int Level, int PotentialLevel, Weapon? Weapon, SkillInfo? SkillInfo, string? VariantId);

/// <summary>장착 무기.</summary>
/// <param name="TemplateId">무기 숫자 ID. 이름/이미지는 게임 테이블로 매핑해야 함.</param>
/// <param name="WeaponLv">무기 레벨.</param>
/// <param name="RefineLv">무기 잠재 (0~5). 같은 무기 중복으로 올라가는 단계.</param>
/// <param name="BreakthroughLv">무기 돌파 단계 (0~4). 레벨 상한을 올리는 단계.</param>
public sealed record Weapon(int TemplateId, int WeaponLv, int RefineLv, int BreakthroughLv);

/// <summary>스킬 정보.</summary>
/// <param name="LevelInfo">스킬별 레벨 목록 (일반 공격, 배틀 스킬, 연계 스킬, 궁극기).</param>
public sealed record SkillInfo(IReadOnlyList<SkillLevelInfo>? LevelInfo);

/// <summary>스킬 하나의 레벨.</summary>
/// <param name="SkillId">스킬 ID. 끝부분으로 스킬 종류가 구분되고, 이름은 게임 테이블로 매핑해야 함.</param>
/// <param name="SkillLevel">현재 스킬 레벨.</param>
/// <param name="SkillMaxLevel">스킬 레벨 상한. 정예화 단계에 따른 현재 상한인지 절대 최대치인지는 미확인.</param>
public sealed record SkillLevelInfo(string SkillId, int SkillLevel, int SkillMaxLevel);
