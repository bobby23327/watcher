#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Watcher.Domain.Investigation;

namespace Watcher.Domain.Tests.Investigation;

[TestClass]
public sealed class ObjectiveCatalogTests
{
    private const string Header = "id,phase,parent_id,fact_id,order,zh_CN,en,notes";
    private const string Primary = "primary,TestPhase,,,1,目标,Objective,";
    private const string Child = "child,TestPhase,primary,fact,1,子目标,Sub-step,";

    [TestMethod]
    public void ReadsAndLooksUpEntriesAndGroupsUsingOrdinalKeys()
    {
        var catalog = ObjectiveCatalog.ParseCsv(WithHeader(Primary, Child));
        Assert.AreEqual(2, catalog.Entries.Count);
        Assert.AreEqual(1, catalog.ByPhase.Count);
        Assert.IsTrue(catalog.TryGetEntry("primary", out var entry));
        Assert.AreSame(entry, catalog.RequireEntry("primary"));
        Assert.IsTrue(catalog.TryGetPhase("TestPhase", out var group));
        Assert.AreSame(group, catalog.RequirePhase("TestPhase"));
        Assert.AreSame(entry, group!.Primary);
        Assert.AreSame(catalog.RequireEntry("child"), group.SubSteps.Single());
        Assert.IsNull(entry!.ParentId);
        Assert.IsNull(entry.FactId);
        Assert.AreEqual(string.Empty, entry.Notes);
        Assert.IsFalse(catalog.TryGetPhase("testphase", out _));
        Assert.IsFalse(catalog.TryGetEntry("Primary", out _));
        Assert.ThrowsException<KeyNotFoundException>(() => catalog.RequirePhase("testphase"));
        Assert.ThrowsException<KeyNotFoundException>(() => catalog.RequireEntry("Primary"));
    }

    [TestMethod]
    public void SortsGroupsAndSubStepsByOrderThenOrdinalId()
    {
        var catalog = ObjectiveCatalog.ParseCsv(WithHeader(
            "sub_late,TestPhase,primary,late_fact,2,后续,Later,",
            "late,LastPhase,,,2,后续,Later,",
            "a_sub,TestPhase,primary,a_fact,1,子目标,Sub-step,",
            Primary,
            "Z_main,FirstPhase,,,1,主目标,Primary,",
            "Z_sub,TestPhase,primary,z_fact,1,子目标,Sub-step,"));

        CollectionAssert.AreEqual(new[] { "Z_main", "primary", "late" },
            catalog.OrderedGroups.Select(group => group.Primary.Id).ToArray());
        CollectionAssert.AreEqual(new[] { "Z_sub", "a_sub", "sub_late" },
            catalog.RequirePhase("TestPhase").SubSteps.Select(step => step.Id).ToArray());
        Assert.AreEqual(0, catalog.RequirePhase("LastPhase").SubSteps.Length);
    }

    [TestMethod]
    public void ReadsRepositoryObjectivesForAllSevenPhasesAndThreeClimateLogs()
    {
        string[] phases = ["OffshoreEscape", "WakeLanternLever", "WakeHarbourDiesel", "RetrieveCores",
            "RaceToWatch", "BlackoutBypass", "OverloadBroadcast"];
        ObjectiveStepDefinition[] climateLogs =
        [
            new("core_legacy", "RetrieveCores", "retrieve_cores", "evac.core-legacy", 1,
                "旧双岛（LEGACY）· 风场数据", "Legacy (LEGACY) · Wind log", "Act 2 子项：旧双岛副岛测风桩"),
            new("core_kittiwake", "RetrieveCores", "retrieve_cores", "evac.core-kittiwake", 2,
                "基蒂韦克（KITTIWAKE）· 气压数据", "Kittiwake (KITTIWAKE) · Barograph log", "Act 2 子项：基蒂韦克红顶信号屋"),
            new("core_spit", "RetrieveCores", "retrieve_cores", "evac.core-spit", 3,
                "浅潮沙嘴（SPIT）· 潮涌数据", "Spit Shoal (SPIT) · Tide log", "Act 2 子项：浅潮沙嘴东侧沙脊水文绞盘"),
        ];
        string csv = File.ReadAllText(RepositoryPath("game/narrative/data/objectives.csv"), Encoding.UTF8);
        var catalog = ObjectiveCatalog.ParseCsv(csv, phases.ToHashSet(StringComparer.Ordinal),
            climateLogs.Select(step => step.FactId!).ToHashSet(StringComparer.Ordinal));

        Assert.AreEqual(10, catalog.Entries.Count);
        Assert.AreEqual(7, catalog.ByPhase.Count);
        CollectionAssert.AreEqual(phases, catalog.OrderedGroups.Select(group => group.Primary.Phase).ToArray());
        var retrieval = catalog.RequirePhase("RetrieveCores");
        Assert.AreEqual("retrieve_cores", retrieval.Primary.Id);
        CollectionAssert.AreEqual(climateLogs, retrieval.SubSteps.ToArray());
    }

    [DataTestMethod]
    [DataRow("\r\n")]
    [DataRow("\n")]
    [DataRow("\r")]
    public void ReadsBomQuotedFieldsEmbeddedNewlinesAndEmptyTrailingRows(string newline)
    {
        string notes = $"line one{newline}line two";
        string csv = "\uFEFF" + Header + newline +
            $"\"primary\",TestPhase,\"\",\"\",1,\"先到港,再返航\",\"Dock, then say \"\"ready\"\"\",\"{notes}\"" + newline + newline;
        var entry = ObjectiveCatalog.ParseCsv(csv).RequireEntry("primary");

        Assert.AreEqual("先到港,再返航", entry.ZhCn);
        Assert.AreEqual("Dock, then say \"ready\"", entry.En);
        Assert.AreEqual(notes, entry.Notes);
        Assert.IsNull(entry.ParentId);
        Assert.IsNull(entry.FactId);
    }

    [TestMethod]
    public void ReadsReorderedCaseInsensitiveHeadersWithAnAdditionalColumn()
    {
        const string csv = " NOTES , EN , ORDER , Parent_ID , PHASE , ID , FACT_ID , ZH_cn , extra \n" +
            " 注 , English , 4 , , Phase , goal , , 中文 , unused ";
        Assert.AreEqual(new ObjectiveStepDefinition("goal", "Phase", null, null, 4, "中文", "English", "注"),
            ObjectiveCatalog.ParseCsv(csv).RequireEntry("goal"));
    }

    [TestMethod]
    public void AllowsTheSameFactUnderDifferentPrimaryObjectives()
    {
        var catalog = ObjectiveCatalog.ParseCsv(WithHeader(Primary, Child,
            "other,OtherPhase,,fact,2,目标,Objective,",
            "other_child,OtherPhase,other,fact,1,子目标,Sub-step,"),
            knownFactIds: new HashSet<string>(StringComparer.Ordinal) { "fact" });

        Assert.AreEqual("fact", catalog.RequirePhase("TestPhase").SubSteps.Single().FactId);
        Assert.AreEqual("fact", catalog.RequirePhase("OtherPhase").SubSteps.Single().FactId);
    }

    [DataTestMethod]
    [DataRow("zh_CN", "目标")]
    [DataRow("zh-CN", "目标")]
    [DataRow(" zh-cN ", "目标")]
    [DataRow("zh", "目标")]
    [DataRow("en", "Objective")]
    [DataRow("fr", "Objective")]
    [DataRow(null, "目标")]
    [DataRow("", "目标")]
    [DataRow(" \t ", "目标")]
    public void ResolvesTextUsingTheRequestedLocale(string? locale, string expected)
    {
        var entry = ObjectiveCatalog.ParseCsv(WithHeader(Primary)).RequireEntry("primary");
        Assert.AreEqual(expected, entry.ResolveText(locale));
    }

    [TestMethod]
    public void RejectsNullCsv()
    {
        var error = Assert.ThrowsException<ArgumentNullException>(() => ObjectiveCatalog.ParseCsv(null!));
        Assert.AreEqual("csvContent", error.ParamName);
    }

    [DataTestMethod]
    [DataRow("", "is empty")]
    [DataRow("\uFEFF\r\n\n", "is empty")]
    [DataRow(Header, "at least one primary objective")]
    [DataRow(Header + "\n" + Child, "at least one primary objective")]
    [DataRow("id,phase,parent_id,fact_id,order,zh_CN,en", "missing required header column 'notes'")]
    [DataRow(Header + ",ID", "duplicate header column 'ID'")]
    [DataRow(Header + "\nprimary,TestPhase,,,1,中文,\"Unclosed", "unterminated quoted field")]
    [DataRow(Header + "\nprimary,TestPhase,,,1,中文,En\"glish,", "unexpected quote")]
    [DataRow(Header + "\nprimary,TestPhase,,,1,中文,\"English\"x,", "after a quoted field")]
    [DataRow(Header + "\nprimary,TestPhase,,,1,中文,English", "expected 8, got 7")]
    [DataRow(Header + "\n" + Primary + ",", "expected 8, got 9")]
    [DataRow(Header + "\n\n" + Primary, "row 2 has the wrong column count")]
    public void RejectsMalformedCsvOrMissingPrimaryObjectives(string csv, string message)
    {
        var error = Assert.ThrowsException<InvalidDataException>(() => ObjectiveCatalog.ParseCsv(csv));
        StringAssert.Contains(error.Message, message);
    }

    [DataTestMethod]
    [DataRow(",TestPhase,,,1,中文,English,", "requires 'id'")]
    [DataRow(" ,TestPhase,,,1,中文,English,", "requires 'id'")]
    [DataRow("primary,,,,1,中文,English,", "requires 'phase'")]
    [DataRow("primary, ,,,1,中文,English,", "requires 'phase'")]
    [DataRow("primary,TestPhase,,,0,中文,English,", "positive integer 'order'")]
    [DataRow("primary,TestPhase,,,-1,中文,English,", "positive integer 'order'")]
    [DataRow("primary,TestPhase,,,1.5,中文,English,", "positive integer 'order'")]
    [DataRow("primary,TestPhase,,,2147483648,中文,English,", "positive integer 'order'")]
    [DataRow("primary,TestPhase,,,1, ,English,", "requires 'zh_CN'")]
    [DataRow("primary,TestPhase,,,1,中文, ,", "requires 'en'")]
    public void RejectsMissingRowFieldsAndInvalidOrder(string row, string message)
    {
        var error = Assert.ThrowsException<InvalidDataException>(() => ObjectiveCatalog.ParseCsv(WithHeader(row)));
        StringAssert.Contains(error.Message, message);
    }

    [DataTestMethod]
    [DataRow("primary,OtherPhase,,,2,中文,English,", "Duplicate objective id 'primary'")]
    [DataRow("other,TestPhase,,,2,中文,English,", "multiple primary objectives")]
    [DataRow("orphan,TestPhase,missing,other_fact,1,中文,English,", "parent_id 'missing' does not exist")]
    [DataRow("self,TestPhase,self,other_fact,1,中文,English,", "cannot be its own parent")]
    [DataRow("nested,TestPhase,child,other_fact,1,中文,English,", "must reference a primary objective")]
    [DataRow("mismatch,testphase,primary,other_fact,1,中文,English,", "does not match parent phase")]
    [DataRow("no_fact,TestPhase,primary,,1,中文,English,", "requires a fact_id")]
    [DataRow("blank_fact,TestPhase,primary, ,1,中文,English,", "requires a fact_id")]
    [DataRow("same_fact,TestPhase,primary,fact,2,中文,English,", "Duplicate sub-step fact_id 'fact'")]
    public void RejectsInvalidHierarchyAndDuplicateIdsOrSiblingFacts(string row, string message)
    {
        var error = Assert.ThrowsException<InvalidDataException>(() => ObjectiveCatalog.ParseCsv(WithHeader(Primary, Child, row)));
        StringAssert.Contains(error.Message, message);
    }

    [TestMethod]
    public void RejectsUnknownPhasesWhenTheKnownSetIsProvided()
    {
        var phases = new HashSet<string>(StringComparer.Ordinal) { "testphase" };
        var error = Assert.ThrowsException<InvalidDataException>(() => ObjectiveCatalog.ParseCsv(WithHeader(Primary), phases));
        StringAssert.Contains(error.Message, "unknown phase 'TestPhase'");
    }

    [DataTestMethod]
    [DataRow("main,OtherPhase,,unregistered,1,中文,English,")]
    [DataRow("sub,TestPhase,primary,unregistered,1,中文,English,")]
    public void RejectsUnknownFactsOnBothLevelsWhenTheKnownSetIsProvided(string row)
    {
        var facts = new HashSet<string>(StringComparer.Ordinal) { "fact" };
        var error = Assert.ThrowsException<InvalidDataException>(() =>
            ObjectiveCatalog.ParseCsv(WithHeader(Primary, row), knownFactIds: facts));
        StringAssert.Contains(error.Message, "unknown fact_id 'unregistered'");
    }

    private static string WithHeader(params string[] rows) => Header + "\n" + string.Join("\n", rows);

    private static string RepositoryPath(string relativePath)
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "project.godot")))
                return Path.Combine(directory.FullName, relativePath);

        throw new DirectoryNotFoundException("Could not locate the Watcher repository from the test output directory.");
    }
}
