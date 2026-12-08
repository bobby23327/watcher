#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Watcher.Domain.Investigation;

namespace Watcher.Domain.Tests.Investigation;

[TestClass]
public sealed class NarrativeCatalogTests
{
    private const string FactsJson = """
        {
          "SchemaVersion": 1,
          "facts": [{
            "id": "callsign", "act": 1, "sourceId": "receiver", "locationId": "watch_station",
            "titleKey": "CALLSIGN_TITLE", "sourceKey": "CALLSIGN_SOURCE", "bodyKey": "CALLSIGN_BODY",
            "artPath": "res://art.webp", "requires": []
          }]
        }
        """;

    private const string TransmissionsJson = """
        {
          "schemaVersion": 1,
          "DefaultVoiceLocale": " en ",
          "transmissions": [
            {
              "id": "radio", "act": 1, "channel": "station_radio", "SPEAKERKEY": "STATION_SEVEN",
              "factOnComplete": "callsign", "sourceId": "receiver",
              "voices": {
                "en": { "status": "in_use", "audioPath": "res://radio.wav", "cues": [
                  { "startSeconds": 0, "endSeconds": 1, "textKey": "FIRST" },
                  { "startSeconds": 1, "endSeconds": 2, "textKey": "SECOND" }
                ] },
                "zh": { "status": "Planned", "audioPath": "", "cues": [] },
                " ZH-cn ": { "status": "planned", "audioPath": "", "cues": [] }
              }
            },
            {
              "id": "remark", "act": 2, "channel": "KeeperRemark", "speakerKey": "KEEPER",
              "factOnComplete": "", "sourceId": "",
              "voices": { "EN": { "status": "InUse", "audioPath": "", "cues": [] } }
            }
          ],
          "remarkGroups": [{
            "kind": "VoyageBoundary", "cooldownSeconds": 90,
            "calmLines": [{ "id": "boundary.calm", "textKey": "BOUNDARY_CALM", "transmissionId": "remark" }],
            "injuredLine": { "id": "boundary.hurt", "textKey": "BOUNDARY_HURT" },
            "storyUrgentLine": { "id": "boundary.urgent", "textKey": "BOUNDARY_URGENT" }
          }]
        }
        """;

    private const string MusicJson = """
        {
          "schemaVersion": 1,
          "records": [{
            "id": "record.theme", "titleKey": "THEME", "diegeticSource": "gramophone",
            "unlockLocation": "watch_station", "audioPath": "res://record.wav", "status": "InUse"
          }],
          "stems": [{
            "id": "stem.storm", "trigger": "weather.storm", "loop": true,
            "fadeInSeconds": 1.25, "fadeOutSeconds": 0, "status": "planned"
          }]
        }
        """;

    [TestMethod]
    public void ReadsCaseInsensitivePropertiesAndBothEnumSpellings()
    {
        var catalog = ReadCatalog();
        Assert.AreEqual("en", catalog.DefaultVoiceLocale);
        Assert.IsTrue(catalog.TryGetFact("callsign", out var fact));
        Assert.AreSame(fact, catalog.RequireFact("callsign"));
        Assert.IsTrue(catalog.IsKnownFactSource("callsign", "receiver"));
        Assert.IsFalse(catalog.IsKnownFactSource("callsign", "Receiver"));

        Assert.IsTrue(catalog.TryGetTransmission("radio", out var radio));
        Assert.AreEqual(TransmissionChannel.StationRadio, radio!.Channel);
        Assert.AreEqual("callsign", radio.FactOnComplete);
        Assert.AreEqual(VoiceAssetStatus.InUse, radio.Voices["en"].Status);
        Assert.AreEqual(VoiceAssetStatus.Planned, radio.Voices["zh"].Status);
        var remark = catalog.RequireTransmission("remark");
        Assert.AreEqual(TransmissionChannel.KeeperRemark, remark.Channel);
        Assert.IsNull(remark.FactOnComplete);
        Assert.IsNull(remark.SourceId);
        Assert.AreEqual(string.Empty, remark.Voices["en"].AudioPath);

        Assert.IsTrue(catalog.TryGetRemarkGroup("VoyageBoundary", out var group));
        Assert.AreEqual(90d, group!.CooldownSeconds);
        Assert.AreEqual(remark.Id, group.CalmLines.Single().TransmissionId);
        Assert.AreEqual("boundary.hurt", group.InjuredLine?.Id);
        Assert.AreEqual("boundary.urgent", group.StoryUrgentLine?.Id);
    }

    [TestMethod]
    public void DefaultCatalogPreservesStationSevenAndExistingRemarkIds()
    {
        var catalog = NarrativeCatalog.Default;
        var fact = catalog.RequireFact(InvestigationJournal.StationSevenCallSignId);
        var transmission = catalog.RequireTransmission("station-07.radio-check");
        var voice = transmission.ResolveVoice("zh-CN", catalog.DefaultVoiceLocale);
        Assert.AreEqual(InvestigationJournal.WatchReceiverSource, fact.SourceId);
        Assert.AreEqual(fact.Id, transmission.FactOnComplete);
        Assert.AreEqual(fact.SourceId, transmission.SourceId);
        Assert.AreEqual("res://game/narrative/voice/station_seven_en.wav", voice.AudioPath);
        Assert.AreEqual(new SubtitleCueDefinition(0.23, 3.86, "RADIO_STATION_07_RADIO_CHECK"), voice.Cues.Single());
        var boundary = catalog.RequireRemarkGroup("VoyageBoundary");
        CollectionAssert.AreEqual(new[] { "voyage-boundary.01", "voyage-boundary.02", "voyage-boundary.03" },
            boundary.CalmLines.Select(line => line.Id).ToArray());
        var magnetic = catalog.RequireRemarkGroup("MagneticAnomaly");
        CollectionAssert.AreEqual(new[] { "magnetic-anomaly.01", "magnetic-anomaly.02" },
            magnetic.CalmLines.Select(line => line.Id).ToArray());
        Assert.IsTrue(magnetic.CalmLines.All(line => line.TextKey == string.Empty));
    }

    [TestMethod]
    public void ResolvesNormalizedExactLocaleBeforePrimaryLanguageAndDefault()
    {
        var radio = ReadCatalog().RequireTransmission("radio");
        Assert.AreSame(radio.Voices["zh_CN"], radio.ResolveVoice(" zh-cN ", "en"));
        Assert.AreSame(radio.Voices["zh"], radio.ResolveVoice("zh-TW", "en"));
        Assert.AreSame(radio.Voices["en"], radio.ResolveVoice("fr-CA", " EN "));
        Assert.AreSame(radio.Voices["en"], radio.ResolveVoice(null, "en"));
        Assert.ThrowsException<InvalidOperationException>(() => radio.ResolveVoice("ja-JP", "fr"));
    }

    [TestMethod]
    public void CuesUseInclusiveBoundsAndReturnTheFirstAtATouchingBoundary()
    {
        var voice = ReadCatalog().RequireTransmission("radio").Voices["en"];
        Assert.AreSame(voice.Cues[0], voice.CueAt(0));
        Assert.AreSame(voice.Cues[0], voice.CueAt(1));
        Assert.AreSame(voice.Cues[1], voice.CueAt(2));
        foreach (double seconds in new[] { -1, 2.01, double.NaN, double.PositiveInfinity, double.NegativeInfinity })
            Assert.IsNull(voice.CueAt(seconds));
    }

    [DataTestMethod]
    [DataRow(-0.5, 0.5)]
    [DataRow(0.5, 1.5)]
    [DataRow(2.0, 2.0)]
    public void RejectsInvalidCueRanges(double start, double end)
    {
        var transmissions = Parse(TransmissionsJson);
        var cue = transmissions["transmissions"]![0]!["voices"]!["en"]!["cues"]![1]!;
        cue["startSeconds"] = start;
        cue["endSeconds"] = end;
        Assert.ThrowsException<InvalidDataException>(() => NarrativeCatalog.FromJson(FactsJson, transmissions.ToJsonString()));
    }

    [DataTestMethod]
    [DataRow("unknown")]
    [DataRow("callsign")]
    [DataRow("echo")]
    public void RejectsMissingPrerequisitesSelfCyclesAndMultiFactCycles(string prerequisite)
    {
        var facts = Parse(FactsJson);
        var entries = facts["facts"]!.AsArray();
        var echo = entries[0]!.DeepClone();
        echo["id"] = "echo";
        echo["requires"] = new JsonArray("callsign");
        entries.Add(echo);
        entries[0]!["requires"] = new JsonArray(prerequisite);
        Assert.ThrowsException<InvalidDataException>(() => NarrativeCatalog.FromJson(facts.ToJsonString(), TransmissionsJson));
    }

    [DataTestMethod]
    [DataRow("facts")]
    [DataRow("transmissions")]
    public void RejectsDuplicateDefinitionIds(string collection)
    {
        var facts = Parse(FactsJson);
        var transmissions = Parse(TransmissionsJson);
        var entries = (facts[collection] ?? transmissions[collection])!.AsArray();
        entries.Add(entries[0]!.DeepClone());
        Assert.ThrowsException<InvalidDataException>(() => NarrativeCatalog.FromJson(facts.ToJsonString(), transmissions.ToJsonString()));
    }

    [DataTestMethod]
    [DataRow("OtherGroup", "boundary.urgent")]
    [DataRow("VoyageBoundary", "other.urgent")]
    public void RejectsDuplicateRemarkGroupKindsAndLineIds(string kind, string urgentId)
    {
        var transmissions = Parse(TransmissionsJson);
        var groups = transmissions["remarkGroups"]!.AsArray();
        var other = groups[0]!.DeepClone();
        other["kind"] = kind;
        other["calmLines"]![0]!["id"] = "other.calm";
        other["injuredLine"]!["id"] = "other.hurt";
        other["storyUrgentLine"]!["id"] = urgentId;
        groups.Add(other);
        Assert.ThrowsException<InvalidDataException>(() => NarrativeCatalog.FromJson(FactsJson, transmissions.ToJsonString()));
    }

    [DataTestMethod]
    [DataRow("factOnComplete", "unknown")]
    [DataRow("channel", "1")]
    [DataRow("SPEAKERKEY", " ")]
    public void RejectsInvalidTransmissionMetadata(string key, string value)
    {
        var transmissions = Parse(TransmissionsJson);
        var radio = transmissions["transmissions"]![0]!;
        radio[key] = value;
        Assert.ThrowsException<InvalidDataException>(() => NarrativeCatalog.FromJson(FactsJson, transmissions.ToJsonString()));
    }

    [TestMethod]
    public void RejectsMissingDefaultVoiceAndMissingRequiredAudio()
    {
        var transmissions = Parse(TransmissionsJson);
        transmissions["DefaultVoiceLocale"] = "ja";
        Assert.ThrowsException<InvalidDataException>(() => NarrativeCatalog.FromJson(FactsJson, transmissions.ToJsonString()));
        transmissions["DefaultVoiceLocale"] = "en";
        transmissions["transmissions"]![0]!["voices"]!["en"]!["audioPath"] = " ";
        Assert.ThrowsException<InvalidDataException>(() => NarrativeCatalog.FromJson(FactsJson, transmissions.ToJsonString()));
    }

    [TestMethod]
    public void RejectsInvalidRemarkGroupsAndUnknownTransmissionReferences()
    {
        var transmissions = Parse(TransmissionsJson);
        var group = transmissions["remarkGroups"]![0]!;
        group["cooldownSeconds"] = 0;
        Assert.ThrowsException<InvalidDataException>(() => NarrativeCatalog.FromJson(FactsJson, transmissions.ToJsonString()));
        group["cooldownSeconds"] = 90;
        var line = group["calmLines"]![0]!;
        line["transmissionId"] = "unknown";
        Assert.ThrowsException<InvalidDataException>(() => NarrativeCatalog.FromJson(FactsJson, transmissions.ToJsonString()));
        group["calmLines"] = new JsonArray();
        Assert.ThrowsException<InvalidDataException>(() => NarrativeCatalog.FromJson(FactsJson, transmissions.ToJsonString()));
    }

    [TestMethod]
    public void RejectsBadSchemaVersionsAndMalformedJson()
    {
        var facts = Parse(FactsJson);
        facts["SchemaVersion"] = 2;
        var transmissions = Parse(TransmissionsJson);
        transmissions["schemaVersion"] = 2;
        Assert.ThrowsException<InvalidDataException>(() => NarrativeCatalog.FromJson(facts.ToJsonString(), TransmissionsJson));
        Assert.ThrowsException<InvalidDataException>(() => NarrativeCatalog.FromJson(FactsJson, transmissions.ToJsonString()));
        Assert.ThrowsException<InvalidDataException>(() => NarrativeCatalog.FromJson("{", TransmissionsJson));
        Assert.ThrowsException<InvalidDataException>(() => NarrativeCatalog.FromJson(FactsJson, "null"));
    }

    [TestMethod]
    public void ReadsRecordsAndStemsWithPlannedAndInUseAssets()
    {
        var music = NarrativeCatalog.ParseMusicCatalog(MusicJson);
        Assert.AreEqual(NarrativeCatalog.SupportedSchemaVersion, music.SchemaVersion);
        Assert.AreEqual(new MusicRecordDefinition("record.theme", "THEME", "res://record.wav", "gramophone",
            "watch_station", VoiceAssetStatus.InUse), music.Records.Single());
        Assert.AreEqual(new MusicStemDefinition("stem.storm", "weather.storm", "", true, 1.25f, 0f,
            VoiceAssetStatus.Planned), music.Stems.Single());
    }

    [DataTestMethod]
    [DataRow("records")]
    [DataRow("stems")]
    public void RejectsDuplicateMusicIds(string collection)
    {
        var music = Parse(MusicJson);
        var entries = music[collection]!.AsArray();
        entries.Add(entries[0]!.DeepClone());
        Assert.ThrowsException<InvalidDataException>(() => NarrativeCatalog.ParseMusicCatalog(music.ToJsonString()));
    }

    [TestMethod]
    public void RejectsInvalidMusicVersionFadesAndMissingInUseAudio()
    {
        var music = Parse(MusicJson);
        music["schemaVersion"] = 2;
        Assert.ThrowsException<InvalidDataException>(() => NarrativeCatalog.ParseMusicCatalog(music.ToJsonString()));
        music["schemaVersion"] = 1;
        var stem = music["stems"]![0]!;
        stem["fadeOutSeconds"] = -1;
        Assert.ThrowsException<InvalidDataException>(() => NarrativeCatalog.ParseMusicCatalog(music.ToJsonString()));
        stem["fadeOutSeconds"] = 0;
        stem["status"] = "in_use";
        Assert.ThrowsException<InvalidDataException>(() => NarrativeCatalog.ParseMusicCatalog(music.ToJsonString()));
        stem["audioPath"] = "res://storm.ogg";
        music["records"]![0]!["audioPath"] = "";
        Assert.ThrowsException<InvalidDataException>(() => NarrativeCatalog.ParseMusicCatalog(music.ToJsonString()));
    }

    private static NarrativeCatalog ReadCatalog() => NarrativeCatalog.FromJson(FactsJson, TransmissionsJson);

    private static JsonObject Parse(string json) => JsonNode.Parse(json)!.AsObject();
}
