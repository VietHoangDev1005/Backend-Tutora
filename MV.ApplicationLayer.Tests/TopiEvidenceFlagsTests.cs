using System.Text.Json;
using MV.ApplicationLayer.ServiceInterfaces;
using Xunit;

namespace MV.ApplicationLayer.Tests;

/// <summary>tutora-ai trả evidence.flags dạng object; hợp đồng cũ đòi chuỗi nên cả lần chạy bị bỏ (2026-11-13).</summary>
public class TopiEvidenceFlagsTests
{
    [Fact]
    public void Flags_AsObjects_Parse()
    {
        const string json = """
            {"lesson_id":"2261792c-5499-4433-a625-797499534dfd","version":"topi-v1.0","models":{},
             "evidence":{"exercises":[],"flags":[{"type":"tutor_math_error_uncorrected","seg":12,"quote":"x"}]},
             "errors":{}}
            """;
        var r = JsonSerializer.Deserialize<TopiRunResponse>(json)!;
        var flag = Assert.Single(r.Evidence!.Flags!);
        Assert.Equal("tutor_math_error_uncorrected", flag.GetProperty("type").GetString());
    }

    [Fact]
    public void Flags_AsStrings_StillParse()
    {
        const string json = """{"lesson_id":"2261792c-5499-4433-a625-797499534dfd","version":"v","models":{},"evidence":{"flags":["old"]}}""";
        var r = JsonSerializer.Deserialize<TopiRunResponse>(json)!;
        Assert.Equal("old", Assert.Single(r.Evidence!.Flags!).GetString());
    }
}
