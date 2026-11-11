namespace MV.DomainLayer.Constants;

/// <summary>recorder.topi_run.status.</summary>
public static class TopiRunStatus
{
    public const string Ok = "ok";
    public const string Failed = "failed";
}

/// <summary>Bốn mức kỹ năng (skills-detector.md): pupil_skill.level, pupil_skill_event.from/to_level.</summary>
public static class SkillLevel
{
    public const string ToDo = "to_do";
    public const string Improving = "improving";
    public const string Standard = "standard";
    public const string Mastered = "mastered";

    public static readonly string[] All = [ToDo, Improving, Standard, Mastered];

    public static bool IsValid(string? level) => level is not null && All.Contains(level);
}

/// <summary>recorder.pupil_skill_event.status.</summary>
public static class SkillEventStatus
{
    public const string Proposed = "proposed";
    public const string Confirmed = "confirmed";
    public const string Rejected = "rejected";
}

/// <summary>Tên các đầu ra của Topi v1 — cũng là tên cờ Topi:Flags:* và khoá JSON trả cho app gia sư.</summary>
public static class TopiOutput
{
    public const string Report = "report";
    public const string Skills = "skills";
    public const string Plan = "plan";
    public const string Tips = "tips";

    public static readonly string[] All = [Report, Skills, Plan, Tips];

    /// <summary>pupil_skill_event.rule cho kỹ năng mới thấy lần đầu (skills.first_seen).</summary>
    public const string FirstSeenRule = "first_seen";
}
