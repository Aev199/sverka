using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using SectionCalc;
using SectionCalc.Profile;
using Xunit;

public class CheckCompletenessTests
{
    static SectionProject Pile()
    {
        var p = SectionProject.Example(SectionKind.Pile);
        p.Conditions.Eccentricity = EccentricityMode.InLoads;
        p.Conditions.ShearCheck = p.Conditions.ShearModelConfirmed = true;
        p.Selection.PileCountMin = p.Selection.PileCountMax = 12;
        p.Selection.Diameters = [25];
        return p;
    }

    static string Word(CheckResult r, SelectionResult? selection = null)
    {
        string path = Path.Combine(Path.GetTempPath(), $"completeness-{Guid.NewGuid():N}.docx");
        try
        {
            ReportWriter.Write(path, r, selection);
            using var doc = WordprocessingDocument.Open(path, false);
            Assert.Empty(new OpenXmlValidator().Validate(doc));
            return doc.MainDocumentPart!.Document.Body!.InnerText;
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData(true, 40, "not_applicable", "двухосном")]
    [InlineData(false, 0, "not_evaluated", "спирали")]
    public void RequestedButSkippedShearBlocksApprovalAndSelection(bool confirmed, double my, string status, string reason)
    {
        var p = Pile();
        p.Conditions.ShearModelConfirmed = confirmed;
        foreach (var load in p.Loads) load.My = my;
        var r = Engine.Check(p);
        Assert.Equal(Verdict.Incomplete, r.Verdict);
        Assert.Contains(r.Summary, x => x.CheckId == "shear_inclined" && x.Status == status);
        Assert.DoesNotContain(r.Summary, x => x.CheckId == "inclined_moment");
        Assert.Contains(reason, ReportWriter.GoverningText(r));
        var selection = Selection.Run(p);
        Assert.Null(selection.Best);
        var candidate = Assert.Single(selection.Outcomes);
        Assert.Null(candidate.Error);
        Assert.Equal(Verdict.Incomplete, candidate.Verdict);
        Assert.Equal("shear_inclined", candidate.Governing?.CheckId);
        string doc = Word(r, selection);
        Assert.Contains("расчёт выполнен не полностью", doc);
        Assert.Contains("Не применять для выдачи КЖ", doc);
        Assert.Contains(reason, doc);
        Assert.DoesNotContain("поперечной силы выполнен", doc);
        Assert.DoesNotContain("требования выполнены", doc, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("принят", doc.Split("Подбор армирования").Last().Split("Примечания").First());
    }

    [Fact]
    public void CompletelyMissingRowsAreTrackedPerCaseAndRequest()
    {
        var c = new Conditions { SecondOrder = SecondOrderMode.SectionOnly, ShearCheck = true, InclinedMoment = true };
        var uls = new List<UlsLoad> { new("u+", "u", -100, 50, 0, 10), new("u-", "u", -100, -50, 0, 10) };
        var sls = new List<SlsAction> { new("u", -100, -100, 50, 50, 0, 0) };
        var rows = Engine.RequestedRows(c, uls, sls, [new("inclined_moment", "M", "u+", "u", "passed", 0.4, "", "", null)]);
        Assert.Contains(rows, x => x.CheckId == "inclined_moment" && x.CaseId == "u-" && x.IsIncomplete);
        Assert.Contains(rows, x => x.CheckId == "crack_width_long" && x.CaseId == "u" && x.IsIncomplete);
        Assert.DoesNotContain(rows, x => x.CheckId.Contains("member"));
        c.InclinedMoment = false;
        c.CrackCategory = CrackCategory.NoCracks;
        var limited = Engine.RequestedRows(c, uls, sls, rows);
        Assert.DoesNotContain(limited, x => x.CheckId == "inclined_moment" || x.CheckId.StartsWith("crack_width"));
        Assert.Contains(limited, x => x.CheckId == "crack_formation" && x.IsIncomplete);
    }

    [Fact]
    public void MissingCheckInOneCombinationIsNotHiddenBehindAnotherCombination()
    {
        var p = Pile();
        p.Loads[1].My = 40;
        var r = Engine.Check(p);
        Assert.Equal(Verdict.Incomplete, r.Verdict);
        var shear = Assert.Single(ReportWriter.SummaryRows(r), x => x.CheckId == "shear_inclined");
        Assert.Equal("2", shear.Combination);
        Assert.Equal("not_applicable", shear.Status);
        Assert.Equal("н/д", ReportWriter.Combinations(r)[1].Cells[2]);
        Assert.NotEqual("н/д", ReportWriter.Combinations(r)[0].Cells[2]);
        Assert.Equal("indeterminate", RequiredReinforcement.Assess(r.Rows.Where(x =>
            x.CheckId is "normal_strength" or "shear_inclined").ToList()).Status);
        p.Loads[0].Mx = 4000;
        var failed = Engine.Check(p);
        Assert.Equal(Verdict.Failed, failed.Verdict);
        Assert.Contains("двухосном", Word(failed));
    }

    [Theory]
    [InlineData(true, SecondOrderMode.Cscore)]
    [InlineData(false, SecondOrderMode.SectionOnly)]
    [InlineData(false, SecondOrderMode.InLoads)]
    public void DisabledChecksDoNotCountAsMissing(bool checkShear, SecondOrderMode secondOrder)
    {
        var p = Pile();
        p.Conditions.ShearCheck = p.Conditions.ShearModelConfirmed = checkShear;
        p.Conditions.SecondOrder = secondOrder;
        if (!checkShear) p.Loads[0].My = 40;
        var r = Engine.Check(p);
        Assert.Equal(Verdict.Passed, r.Verdict);
        Assert.DoesNotContain(r.Summary, x => x.CheckId == "inclined_moment");
        Assert.Equal(checkShear, r.Summary.Any(x => x.CheckId == "shear_inclined"));
        Assert.Contains("Не применять для выдачи КЖ", ReportWriter.GoverningText(r));
        Assert.NotNull(Selection.Run(p).Best);
    }

    [Theory]
    [InlineData(CrackCategory.LimitedWidth)]
    [InlineData(CrackCategory.NoCracks)]
    public void UnstableServiceCaseIsNotInformationalOrEvidenceOfNoCracks(CrackCategory category)
    {
        var p = Pile();
        p.Conditions.CrackCategory = category;
        p.Conditions.ReliabilitySls = 1000; // Stress the SLS stability gate, not the ULS inputs.
        var r = Engine.Check(p);
        Assert.Contains(r.Rows, x => x.CheckId == "sls_member_stability" && x.Status == "unstable");
        Assert.Equal(Verdict.Failed, r.Verdict);
        Assert.Contains(r.Summary, x => x.CheckId == "sls_member_stability" && x.IsFailure);
        Assert.DoesNotContain("Трещины не образуются ни в одном сочетании", Word(r));
        Assert.Equal("н/д", ReportWriter.Combinations(r)[0].Cells[3]);
    }

    [Fact]
    public void IndeterminateStrengthIsNotABorderlineRatioOrFailure()
    {
        var p = Pile();
        p.Loads = [new LoadRow { Name = "1", Q = 10 }];
        var r = Engine.Check(p);
        Assert.Contains(r.Rows, x => x.CheckId == "normal_strength" && x.Status == "indeterminate");
        Assert.Equal(Verdict.Incomplete, r.Verdict);
        Assert.DoesNotContain("на пределе", ReportWriter.VerdictText(r.Verdict));
        Assert.DoesNotContain("не обеспечена прочность", Word(r));
    }
}
