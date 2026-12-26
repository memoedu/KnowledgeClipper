using KnowledgeClipper.Workflow;
using System.Text.Json;
using static Browser;

public sealed partial class BrowserSession
{
    async Task Read(bool play, bool generate)
    {
        var text = material.SelectedText;
        var key = LanguageHistoryLookup.Key(text);
        var records = await Port<LanguageHistoryCandidate[]>("history", key);
        var history = new LanguageHistoryMatch(records.Where(x => x.SessionId != draft.Id).ToArray());
        var sentence = material.LookupContextText ?? material.ContextText;
        Task<LanguageLookupResult?> Meaning() => Lookup();
        async Task<LanguageLookupResult?> Lookup()
        {
            if (draft.Lookup != null && draft.Lookup.ContextText == sentence) return draft.Lookup;
            try {
                if (string.IsNullOrWhiteSpace(sentence)) { draft.LookupError = "未识别到当前句子"; Publish(); return null; }
                var cached = ReadingHistoryPolicy.Meaning(history, sentence);
                var path = File.Exists(Overrides + "/lookup-meaning.md") ? Overrides : Defaults;
                using var lookupHttp = new HttpClient(new Transport("lookup")) { Timeout = Timeout.InfiniteTimeSpan };
                var lookupContent = new ContentModule(lookupHttp, () => "host");
                draft.Lookup = cached ?? (await lookupContent.LookupMeaningAsync(material, settings, File.ReadAllText(path + "/lookup-meaning.md"), lifetime.Token)) with
                { Source = ReadingHistoryPolicy.LookupSource };
                draft.LookupError = null;
            } catch (Exception ex) { draft.LookupError = ex.Message; }
            Publish();
            return draft.Lookup;
        }
        var meaning = Meaning();
        var verbatimSelection = false;
        async Task Speak()
        {
            if (!play) return;
            try {
                if (draft.AudioPath == null) {
                    var reuse = await ReadingHistoryPolicy.Recording(history, material, settings.ContextEnabled, meaning);
                    if (reuse != null) {
                        draft.ReusedSpeech = new(reuse.AudioSourceDraftId, reuse.AudioText, reuse.AudioSettings, reuse.AudioPath!);
                        draft.AudioPath = reuse.AudioPath;
                        verbatimSelection = reuse.VerbatimSelection;
                    } else {
                        var parts = ReadingSpeech.Parts(text);
                        var math = parts.Any(part => part.Math);
                        var voice = ReadingSpeech.VoiceSettings(text,settings);
                        draft.AudioPath = await Port<string>("synthesize", new {
                            text = math ? text : StreamingSpeech.SpokenText(text, voice), math = math ? parts : null, voice = StreamingSpeech.SelectVoice(text, voice),
                            style = "", settings.RatePercent, settings.VolumePercent, settings.PitchHz,
                            cacheKey = StreamingSpeech.AudioCacheKey(text, SpeechPurpose.Selection, settings), id = draft.Id
                        }, lifetime.Token);
                        draft.RecordedText = text;
                        verbatimSelection = true;
                    }
                }
                speechError = "";
                await Port<bool>("play", new { key = draft.AudioPath, play = settings.SpeechAutoPlay || !generate });
            } catch (Exception ex) { speechError = ex.Message; }
            Publish();
        }
        var speaking = Speak();
        try {
            if (generate) {
                draft.HistoryReplayOnly = ReadingHistoryPolicy.ReplayOnly(route.Quick, history);
                if (!draft.HistoryReplayOnly) {
                    var selected = LanguageModes.Select(modes, material, settings.Practice, readMode);
                    languageCards.Clear();
                    languageCards.AddRange(LanguageModeCards.Ensure(draft, selected, drafts));
                    await ReadingCards.Prepare(draft, languageCards.ToArray(), drafts, content, http, lifetime.Token, Publish);
                    if (route.Quick) {
                        await speaking;
                        if (speechError.Length != 0) throw new InvalidOperationException(speechError);
                        FloatingQuickImport.CheckLanguageCards(languageCards);
                        foreach (var child in languageCards) await SaveLanguage(child);
                    }
                } else status = "已复用历史记录";
            }
        } finally {
            await Task.WhenAll(meaning, speaking);
            var pronunciation = draft.ReusedSpeech == null ? draft.Lookup?.Pronunciation :
                history.Candidates.FirstOrDefault(c => c.AudioSourceDraftId == draft.ReusedSpeech.SourceDraftId)?.Pronunciation;
            // Existing drafts did not record the synthesis input. Preserve the
            // original scope of their saved audio when an explicit replay updates history.
            var recordedText = draft.ReusedSpeech?.Text ?? draft.RecordedText ??
                (draft.AudioPath != null && draft.Settings.ContextEnabled &&
                    draft.Original.ContextText is { } context && ReadingSpeech.HasFormula(context) ? context : text);
            var candidate = new LanguageHistoryCandidate(draft.Id, draft.Id, draft.Lookup, pronunciation,
                material.ContextText, draft.ReusedSpeech == null ? material.ContextText :
                    history.Candidates.FirstOrDefault(c => c.AudioSourceDraftId == draft.ReusedSpeech.SourceDraftId)?.AudioContextText,
                recordedText, draft.ReusedSpeech?.Settings ?? settings, draft.AudioPath,
                draft.ReusedSpeech?.SourceDraftId ?? draft.Id, draft.AudioPath != null, languageCards.Any(c => receipts.ContainsKey(c.Id)),
                verbatimSelection || records.Any(c => c.AudioPath == draft.AudioPath && c.VerbatimSelection));
            await Port<bool>("remember", new { key, candidate });
        }
    }

    (string Front, string Back) LanguageFaces(ClipDraft child)
    {
        var mode = modes.Modes.Single(m => m.Definition.Id == child.ModeId).Definition;
        var fields = child.PreviewContent?.Fields ?? throw new InvalidDataException("此模式尚未生成结果。");
        var faces = PublishedLanguage.Render(mode, child.Material, fields);
        return mode.Practice == PracticeChoice.Writing ? (faces.WritingFront, faces.WritingBack) : (faces.ReadingFront, faces.ReadingBack);
    }

    async Task SaveLanguage(ClipDraft child)
    {
        var (front, back) = LanguageFaces(child);
        var frontImages = ChatMarkdown.ReferencedImages(front, collection).ToList();
        if (material.FrontImage is { } primary && frontImages.All(i => i.Sha256 != primary.Sha256)) frontImages.Insert(0, primary);
        await SaveFields(child.Id, "card", child.ModeId!, front, back, frontImages, ChatMarkdown.ReferencedImages(back, collection),
            child.Practice == PracticeChoice.Reading ? draft.AudioPath : null, origin: child);
    }
}
