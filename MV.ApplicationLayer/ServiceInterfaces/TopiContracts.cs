using System.Text.Json;
using System.Text.Json.Serialization;

namespace MV.ApplicationLayer.ServiceInterfaces;

// DTO của tutora-ai POST /api/v1/topi/run — tên trường theo topi-api-contract.md (snake_case).
// Đổi tên ở hợp đồng trước, rồi mới đổi ở đây.

/// <summary>Kết quả gọi /topi/run: <see cref="RawJson"/> là body nguyên văn để lưu vào topi_run.response.</summary>
public sealed record TopiRunResult(TopiRunResponse? Response, string? RawJson, string? Error)
{
    public bool Ok => Response is not null && Error is null;

    public static TopiRunResult Fail(string error, string? rawJson = null) => new(null, rawJson, error);
}

public sealed class TopiRunRequest
{
    [JsonPropertyName("lesson_id")] public Guid LessonId { get; set; }
    [JsonPropertyName("student_id")] public Guid StudentId { get; set; }
    /// <summary>yyyy-MM-dd, giờ Việt Nam.</summary>
    [JsonPropertyName("lesson_date")] public string? LessonDate { get; set; }
    [JsonPropertyName("grade")] public int? Grade { get; set; }
    [JsonPropertyName("subject")] public string Subject { get; set; } = "math";
    [JsonPropertyName("duration_sec")] public int? DurationSec { get; set; }
    [JsonPropertyName("booked_min")] public int? BookedMin { get; set; }
    [JsonPropertyName("transcript")] public TopiTranscript Transcript { get; set; } = new();
    [JsonPropertyName("skill_states")] public List<TopiSkillState> SkillStates { get; set; } = [];
    [JsonPropertyName("last_homework")] public TopiQuote? LastHomework { get; set; }
    [JsonPropertyName("outputs")] public List<string> Outputs { get; set; } = [];
}

public sealed class TopiTranscript
{
    [JsonPropertyName("segments")] public List<TopiSegment> Segments { get; set; } = [];
}

public sealed class TopiSegment
{
    [JsonPropertyName("start")] public double Start { get; set; }
    /// <summary>tutor | student | unknown.</summary>
    [JsonPropertyName("speaker")] public string Speaker { get; set; } = "unknown";
    [JsonPropertyName("text")] public string Text { get; set; } = "";
}

public sealed class TopiSkillState
{
    [JsonPropertyName("node")] public string Node { get; set; } = "";
    [JsonPropertyName("level")] public string Level { get; set; } = "";
    [JsonPropertyName("first_seen")] public string? FirstSeen { get; set; }
    [JsonPropertyName("last_change")] public string? LastChange { get; set; }
    /// <summary>Ngày lên mức standard (cho luật mastered: ≥ 21 ngày sau); null nếu chưa standard.</summary>
    [JsonPropertyName("standard_since")] public string? StandardSince { get; set; }
    [JsonPropertyName("observations")] public List<TopiSkillStateObservation> Observations { get; set; } = [];
}

/// <summary>GET /api/recording/app/topi/students/{id}/skills — app gia sư (camelCase như các API app khác).</summary>
public sealed class TopiPupilSkillsResponse
{
    public Guid StudentId { get; set; }
    public List<TopiPupilSkill> Skills { get; set; } = [];
}

public sealed class TopiPupilSkill
{
    public string Node { get; set; } = "";
    public string? NameVi { get; set; }
    public short? Grade { get; set; }
    public string Level { get; set; } = "";
    public string? FirstSeen { get; set; }
    public string? LastChange { get; set; }
    public string? StandardSince { get; set; }
    /// <summary>standard: ngày sớm nhất kiểm tra lại để lên mastered (standard_since + 21 ngày).</summary>
    public string? ReviewFrom { get; set; }
    /// <summary>Số buổi có quan sát kỹ năng này (trong 10 buổi gần nhất có kết quả Topi).</summary>
    public int LessonsSeen { get; set; }
}

public sealed class TopiSkillStateObservation
{
    [JsonPropertyName("lesson_date")] public string? LessonDate { get; set; }
    /// <summary>alone | hint | wrong.</summary>
    [JsonPropertyName("outcome")] public string? Outcome { get; set; }
}

public sealed class TopiQuote
{
    [JsonPropertyName("seg")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Seg { get; set; }
    [JsonPropertyName("quote")] public string? Quote { get; set; }
}

// ── Response ────────────────────────────────────────────────────────────────

public sealed class TopiRunResponse
{
    [JsonPropertyName("lesson_id")] public Guid LessonId { get; set; }
    [JsonPropertyName("version")] public string? Version { get; set; }
    [JsonPropertyName("models")] public Dictionary<string, string?>? Models { get; set; }
    [JsonPropertyName("evidence")] public TopiEvidence? Evidence { get; set; }
    [JsonPropertyName("report")] public TopiReport? Report { get; set; }
    [JsonPropertyName("skills")] public TopiSkills? Skills { get; set; }
    [JsonPropertyName("plan")] public TopiPlan? Plan { get; set; }
    [JsonPropertyName("tips")] public TopiTips? Tips { get; set; }
    /// <summary>Đầu ra lỗi → null ở trên, lý do ở đây (khoá = tên đầu ra).</summary>
    [JsonPropertyName("errors")] public Dictionary<string, string?>? Errors { get; set; }
}

public sealed class TopiEvidence
{
    [JsonPropertyName("exercises")] public List<TopiExercise>? Exercises { get; set; }
    [JsonPropertyName("tutor_events")] public List<TopiEvent>? TutorEvents { get; set; }
    [JsonPropertyName("pupil_events")] public List<TopiEvent>? PupilEvents { get; set; }
    [JsonPropertyName("homework_set")] public TopiQuote? HomeworkSet { get; set; }
    /// <summary>Mọi bài về nhà của buổi (tutora-ai từ 2026-11-19, finding HW-ONE): {seg, quote, task, due, due_seg, due_quote}.
    /// Giữ dạng JSON thô; homework_set vẫn là câu của bài đầu tiên cho kết quả cũ.</summary>
    [JsonPropertyName("homework_tasks")] public List<JsonElement>? HomeworkTasks { get; set; }
    /// <summary>Cờ của tutora-ai: {type, seg, quote} (tutor_math_error_uncorrected | criticism_person).
    /// Giữ dạng JSON thô — backend chưa đọc, chỉ lưu trong topi_run.response; chuỗi cũ vẫn đọc được.</summary>
    [JsonPropertyName("flags")] public List<JsonElement>? Flags { get; set; }
    [JsonPropertyName("check")] public TopiCheck? Check { get; set; }
}

public sealed class TopiExercise
{
    [JsonPropertyName("id")] public string? Id { get; set; }
    [JsonPropertyName("start_seg")] public int? StartSeg { get; set; }
    [JsonPropertyName("end_seg")] public int? EndSeg { get; set; }
    [JsonPropertyName("kind")] public string? Kind { get; set; }
    [JsonPropertyName("first_actor")] public string? FirstActor { get; set; }
    [JsonPropertyName("first_help")] public string? FirstHelp { get; set; }
    [JsonPropertyName("result")] public string? Result { get; set; }
}

public sealed class TopiEvent
{
    [JsonPropertyName("type")] public string? Type { get; set; }
    [JsonPropertyName("seg")] public int? Seg { get; set; }
    [JsonPropertyName("ts")] public double? Ts { get; set; }
    [JsonPropertyName("quote")] public string? Quote { get; set; }
    [JsonPropertyName("exercise_id")] public string? ExerciseId { get; set; }
    [JsonPropertyName("error_type")] public string? ErrorType { get; set; }
    [JsonPropertyName("skill_node")] public string? SkillNode { get; set; }
    [JsonPropertyName("earlier_grade")] public bool? EarlierGrade { get; set; }
}

public sealed class TopiCheck
{
    [JsonPropertyName("kept")] public int Kept { get; set; }
    [JsonPropertyName("dropped")] public List<TopiDropped>? Dropped { get; set; }
}

public sealed class TopiDropped
{
    [JsonPropertyName("label")] public string? Label { get; set; }
    [JsonPropertyName("reason")] public string? Reason { get; set; }
}

public sealed class TopiReport
{
    [JsonPropertyName("lesson_content")] public TopiCitedText? LessonContent { get; set; }
    [JsonPropertyName("homework")] public TopiCitedText? Homework { get; set; }
    [JsonPropertyName("tutor_notes")] public TopiCitedText? TutorNotes { get; set; }
    [JsonPropertyName("zalo")] public TopiZalo? Zalo { get; set; }
    [JsonPropertyName("quality_line")] public string? QualityLine { get; set; }
}

public sealed class TopiCitedText
{
    [JsonPropertyName("text")] public string? Text { get; set; }
    [JsonPropertyName("cites")] public List<string>? Cites { get; set; }
}

public sealed class TopiZalo
{
    [JsonPropertyName("content")] public string? Content { get; set; }
    [JsonPropertyName("homework")] public string? Homework { get; set; }
    [JsonPropertyName("notes")] public string? Notes { get; set; }
}

public sealed class TopiSkills
{
    [JsonPropertyName("observations")] public List<TopiObservation>? Observations { get; set; }
    [JsonPropertyName("proposed_changes")] public List<TopiProposedChange>? ProposedChanges { get; set; }
    [JsonPropertyName("first_seen")] public List<TopiFirstSeen>? FirstSeen { get; set; }
}

public sealed class TopiObservation
{
    [JsonPropertyName("node")] public string? Node { get; set; }
    [JsonPropertyName("exercise_id")] public string? ExerciseId { get; set; }
    [JsonPropertyName("outcome")] public string? Outcome { get; set; }
    [JsonPropertyName("seg")] public int? Seg { get; set; }
    [JsonPropertyName("quote")] public string? Quote { get; set; }
}

public sealed class TopiProposedChange
{
    [JsonPropertyName("node")] public string? Node { get; set; }
    [JsonPropertyName("from")] public string? From { get; set; }
    [JsonPropertyName("to")] public string? To { get; set; }
    [JsonPropertyName("star")] public bool Star { get; set; }
    [JsonPropertyName("rule")] public string? Rule { get; set; }
    [JsonPropertyName("evidence_segs")] public List<int>? EvidenceSegs { get; set; }
}

public sealed class TopiFirstSeen
{
    [JsonPropertyName("node")] public string? Node { get; set; }
    [JsonPropertyName("level")] public string? Level { get; set; }
}

public sealed class TopiPlan
{
    [JsonPropertyName("gaps")] public List<TopiGap>? Gaps { get; set; }
    [JsonPropertyName("steps")] public List<TopiStep>? Steps { get; set; }
}

public sealed class TopiGap
{
    [JsonPropertyName("rank")] public int Rank { get; set; }
    [JsonPropertyName("node")] public string? Node { get; set; }
    [JsonPropertyName("title")] public string? Title { get; set; }
    [JsonPropertyName("wrong")] public string? Wrong { get; set; }
    [JsonPropertyName("right")] public string? Right { get; set; }
    [JsonPropertyName("role")] public string? Role { get; set; }
    [JsonPropertyName("seen_in_lessons")] public int? SeenInLessons { get; set; }
}

public sealed class TopiStep
{
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("minutes")] public int? Minutes { get; set; }
    [JsonPropertyName("asks")] public List<TopiAsk>? Asks { get; set; }
}

public sealed class TopiAsk
{
    [JsonPropertyName("say")] public string? Say { get; set; }
    [JsonPropertyName("problem")] public string? Problem { get; set; }
    [JsonPropertyName("answer")] public string? Answer { get; set; }
    [JsonPropertyName("verified")] public bool? Verified { get; set; }
}

public sealed class TopiTips
{
    [JsonPropertyName("did_well")] public TopiTip? DidWell { get; set; }
    [JsonPropertyName("try_next")] public TopiTip? TryNext { get; set; }
    [JsonPropertyName("talk_more")] public TopiTip? TalkMore { get; set; }
    [JsonPropertyName("habit")] public TopiHabit? Habit { get; set; }
}

public sealed class TopiTip
{
    [JsonPropertyName("text")] public string? Text { get; set; }
    [JsonPropertyName("seg")] public int? Seg { get; set; }
    [JsonPropertyName("quote")] public string? Quote { get; set; }
}

public sealed class TopiHabit
{
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("cause")] public string? Cause { get; set; }
    [JsonPropertyName("plan")] public string? Plan { get; set; }
    [JsonPropertyName("segs")] public List<int>? Segs { get; set; }
}
