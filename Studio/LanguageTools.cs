using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using Microsoft.Win32;

namespace Scribe;

public sealed record TranslatedPhrase(string Source, string Text);

public sealed class TranslationDisplay : INotifyPropertyChanged
{
    static readonly ConditionalWeakTable<Line, TranslationDisplay> Items = new();
    internal static TranslationDisplay For(Line line) => Items.GetOrCreateValue(line);
    public string Text { get; private set; } = "";
    public FlowDirection Direction => Text.EnumerateRunes().FirstOrDefault(Rune.IsLetter).Value is >= 0x0590 and <= 0x08FF or >= 0xFB1D and <= 0xFEFC ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
    public event PropertyChangedEventHandler? PropertyChanged;
    internal void Update(string text)
    {
        if (Text == text) return;
        Text = text;
        PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(nameof(Text)));
        PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(nameof(Direction)));
    }
}

public partial class MainWindow
{
    sealed record Choice(string Code, string Name)
    {
        public override string ToString() => Name;
    }
    string SpokenCode => (Spoken.SelectedItem as Choice)?.Code ?? "auto";
    string TargetCode => (Target.SelectedItem as Choice)?.Code ?? "en";
    static string SpeechName(string code) => code switch
    {
        "auto" => "Automatic", "zh" => "Mandarin", _ => Translator.Languages.GetValueOrDefault(code, code)
    };

    void SetupLanguages()
    {
        Spoken.ItemsSource = Engine.SpokenLanguages.Select(c => new Choice(c, SpeechName(c)))
            .OrderBy(c => c.Code != "auto").ThenBy(c => c.Name).ToArray();
        Spoken.SelectedValuePath = Target.SelectedValuePath = nameof(Choice.Code);
        Spoken.SelectedValue = "auto";
        Target.ItemsSource = Translator.Languages.Select(p => new Choice(p.Key,p.Value)).OrderBy(c => c.Name).ToArray();
        Target.SelectedValue = "en";
        TranslationOn.Click += (_,_) => TranslationChanged();
        Target.SelectionChanged += (_,_) => TranslationChanged();
    }

    void LoadLanguages(Session session)
    {
        if (Saved)
        {
            Target.SelectedValue = Translator.Languages.ContainsKey(session.TargetLanguage) ? session.TargetLanguage : "en";
            TranslationOn.IsChecked = session.Translate;
        }
        RestartTranslations();
    }

    void TranslationChanged()
    {
        if (loading || !Saved) return;
        current.Translate = TranslationOn.IsChecked == true;
        if (current.TargetLanguage != TargetCode)
        {
            current.Translations.Clear();
            current.TargetLanguage = TargetCode;
        }
        dirty = true;
        RestartTranslations();
        if (Find.Text.Length > 0) RefreshLines();
        if (!Busy) Save();
    }

    CancellationTokenSource? translationCancel;
    TranslationWorker? translationWorker;
    Task translationTask = Task.CompletedTask;
    int nextTranslation;
    bool translationFailed;
    readonly HashSet<int> phraseFailures = new();
    DateTime lastTranslationSave;

    void StopTranslation()
    {
        translationCancel?.Cancel();
        translationCancel?.Dispose();
        translationCancel = null;
        translationWorker?.Dispose();
        translationWorker = null;
        translationTask = Task.CompletedTask;
    }

    void RestartTranslations()
    {
        StopTranslation();
        nextTranslation = 0;
        translationFailed = false;
        phraseFailures.Clear();
        lastTranslationSave = DateTime.UtcNow;
        RetryTranslation.Visibility = CopyTranslation.Visibility = Visibility.Collapsed;
        ExportTranslation.Visibility = ShowIf(Saved && current.Translate);
        ExportTranslation.IsEnabled = false;
        TranslationStatus.Visibility = Visibility.Collapsed;
        foreach (int key in current.Translations.Keys.Where(i => i < 0 || i >= current.Lines.Count).ToArray()) current.Translations.Remove(key);
        for (int i = 0; i < current.Lines.Count; i++)
        {
            var line = current.Lines[i];
            if (current.Translations.TryGetValue(i,out var phrase) &&
                (phrase == null || phrase.Source != line.Text || (string.IsNullOrWhiteSpace(phrase.Text) && !string.IsNullOrWhiteSpace(line.Text))))
                current.Translations.Remove(i);
            line.Rendering.Update(current.Translate ? current.Translations.GetValueOrDefault(i)?.Text ?? "" : "");
        }
        QueueTranslations();
    }

    void RetryTranslationClick(object sender, RoutedEventArgs e) => RestartTranslations();

    void TranslationProgress(Session session, bool running)
    {
        int total = session.Lines.Count;
        int done = session.Translations.Count;
        TranslationStatus.Visibility = ShowIf(Saved && session.Translate);
        RetryTranslation.Visibility = ShowIf(session.Translate && (translationFailed || phraseFailures.Count > 0) && !running);
        TranslationStatus.Text = translationFailed
            ? $"Translation paused at {done:N0}/{total:N0}. Retry to continue. Original text is safe."
            : phraseFailures.Count > 0 && !running
                ? $"{done:N0}/{total:N0} translated. {phraseFailures.Count:N0} phrases need retry."
                : total == 0 ? "Offline translation is ready for speech."
                : running ? $"Translating locally · {done:N0}/{total:N0}"
                : $"{done:N0}/{total:N0} translated locally · {SpeechName(session.TargetLanguage)}";
        ExportTranslation.IsEnabled = total > 0 && done == total && !translationFailed && phraseFailures.Count == 0;
        CopyTranslation.Visibility = ShowIf(ExportTranslation.IsEnabled);
    }

    void QueueTranslations()
    {
        if (closeWhenDone || !current.Translate || !Saved || translationFailed || !translationTask.IsCompleted) return;
        while (nextTranslation < current.Lines.Count && current.Translations.ContainsKey(nextTranslation))
            nextTranslation++;
        if (nextTranslation >= current.Lines.Count)
        {
            TranslationProgress(current,false);
            return;
        }
        ExportTranslation.IsEnabled = false;
        CopyTranslation.Visibility = Visibility.Collapsed;
        translationCancel ??= new();
        translationTask = TranslateOutstanding(current,translationCancel.Token);
    }

    async Task TranslateOutstanding(Session session, CancellationToken token)
    {
        TranslationStatus.Visibility = Visibility.Visible;
        try
        {
            await Task.Yield();
            while (!token.IsCancellationRequested && nextTranslation < session.Lines.Count)
            {
                int index = nextTranslation;
                var line = session.Lines[index];
                if (!session.Translations.ContainsKey(index))
                {
                    TranslationStatus.Text = $"Translating locally   ·   {index+1:N0} of {session.Lines.Count:N0}";
                    string text = line.Text;
                    try
                    {
                        if (session.Language != session.TargetLanguage && !string.IsNullOrWhiteSpace(text))
                        {
                            translationWorker ??= new TranslationWorker(session.TargetLanguage);
                            text = await translationWorker.ConvertAsync(text,token);
                        }
                    }
                    catch (PhraseTranslationException) when (!token.IsCancellationRequested)
                    {
                        phraseFailures.Add(index);
                        nextTranslation++;
                        TranslationProgress(session,true);
                        continue;
                    }
                    if (token.IsCancellationRequested) return;
                    line.Rendering.Update(text);
                    session.Translations[index] = new(line.Text,text);
                    dirty = true;
                    TranslationProgress(session,true);
                    if (Find.Text.Trim().Length > 0 && text.Contains(Find.Text.Trim(),StringComparison.CurrentCultureIgnoreCase)) RefreshLines();
                    if (DateTime.UtcNow-lastTranslationSave > TimeSpan.FromSeconds(30))
                    {
                        lastTranslationSave = DateTime.UtcNow;
                        Save();
                    }
                }
                nextTranslation++;
                if (nextTranslation % 64 == 0) await Task.Yield();
            }
            if (token.IsCancellationRequested) return;
            TranslationProgress(session,false);
            if (Busy && Follow.IsChecked == true) FollowNewest();
            if (!Busy) Save();
        }
        catch (Exception) when (token.IsCancellationRequested) { }
        catch (Exception)
        {
            translationFailed = true;
            TranslationProgress(session,false);
            if (!Busy) Save();
        }
        finally
        {
            if (!token.IsCancellationRequested && (!Busy || translationFailed))
            {
                translationWorker?.Dispose();
                translationWorker = null;
            }
        }
    }

    internal static Session TranslatedCopy(Session original, bool bilingual = false)
    {
        var copy = new Session { Title = original.Title, Language = original.TargetLanguage };
        for (int i = 0; i < original.Lines.Count; i++)
        {
            var line = original.Lines[i];
            if (!original.Translations.TryGetValue(i,out var value) || value.Source != line.Text)
                throw new InvalidOperationException("Wait for translation to finish before exporting.");
            copy.Lines.Add(line with { Text = bilingual && value.Text != line.Text ? line.Text + "\n" + value.Text : value.Text });
        }
        return copy;
    }

    void CopyTranslationClick(object sender, RoutedEventArgs e)
    {
        if (!current.Translate || !ExportTranslation.IsEnabled) return;
        CopyTranscript(string.Join(Environment.NewLine,Lines.Items.Cast<Line>().Select(l => l.Author + l.Rendering.Text)));
    }

    void SaveTranslation(object sender, RoutedEventArgs e)
    {
        if (!current.Translate || !ExportTranslation.IsEnabled) return;
        var session = current;
        var dlg = new SaveFileDialog
        {
            FileName = string.Concat(current.Title.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)) + "-" + TargetCode,
            Filter = "Translated text|*.txt|Translated SubRip subtitles|*.srt|Translated WebVTT subtitles|*.vtt|Bilingual text|*.txt|Bilingual SubRip subtitles|*.srt|Bilingual WebVTT subtitles|*.vtt",
            AddExtension = true, OverwritePrompt = true
        };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            var path = Path.GetFullPath(dlg.FileName);
            if (path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new IOException("Choose a location outside the session library.");
            var translated = TranslatedCopy(session,dlg.FilterIndex > 3);
            Library.Write(path,translated.Export(new[] { "txt","srt","vtt" }[(dlg.FilterIndex-1)%3]));
            Status.Text = "Translation exported to " + path;
        }
        catch (Exception ex) { Warn(ex.Message); }
    }
}
