using System.Text.RegularExpressions;
using CiscoSim.Engine;

namespace CiscoSim.Tests;

/// <summary>全レッスンの模範解答を新しい環境で順に実行し、各手順の採点が合格になること、CLI のエラーが出ないことを確かめる。</summary>
public class CurriculumTests
{
    public static IEnumerable<object[]> LessonIds => Curriculum.AllLessons.Select(l => new object[] { l.Id });

    static readonly Regex CliError = new(@"% Invalid|% Incomplete|% Ambiguous|ERROR: %|Invalid command at|% Unknown command|内部エラー", RegexOptions.Compiled);

    [Theory]
    [MemberData(nameof(LessonIds))]
    public void ModelAnswersPass(string id)
    {
        var lesson = Curriculum.AllLessons.First(l => l.Id == id);
        var lab = new LabContext();
        if (lesson.Prepare != null) lab.RunScript(lesson.Prepare);
        for (int i = 0; i < lesson.Steps.Count; i++)
        {
            var s = lesson.Steps[i];
            // 採点が甘すぎないこと: 解答を実行する前は不合格
            Assert.False(s.Check(lab).Ok, $"{id} 手順 {i + 1}「{s.Instruction}」は、解答を実行する前から合格になっている");
            int before = lab.Journal.Count;
            var output = lab.RunScript(s.Answer);
            // 意図してエラーを見せる手順(L20 の router bgp)以外は、CLI のエラーが出ないこと
            var bad = lab.Journal.Skip(before).Where(j => j.Output != null && CliError.IsMatch(j.Output)).ToList();
            if (!(id == "L20" && i == 2))
                Assert.True(bad.Count == 0, $"{id} 手順 {i + 1}: CLI エラー\n" + string.Join("\n", bad.Select(j => $"[{j.Dev?.Name}] {j.Cmd}\n{j.Output}")));
            var r = s.Check(lab);
            Assert.True(r.Ok, $"{id} 手順 {i + 1}「{s.Instruction}」が不合格: {r.Message}\n--- 出力 ---\n{output}");
        }
    }

    [Fact]
    public void LessonIdsAreUniqueAndOrdered()
    {
        var ids = Curriculum.AllLessons.Select(l => l.Id).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.Equal(28, ids.Count);
        foreach (var l in Curriculum.AllLessons)
        {
            Assert.False(string.IsNullOrWhiteSpace(l.Intro));
            Assert.NotEmpty(l.Steps);
            foreach (var s in l.Steps) { Assert.False(string.IsNullOrWhiteSpace(s.Explanation)); Assert.NotNull(s.Check); }
        }
    }
}
