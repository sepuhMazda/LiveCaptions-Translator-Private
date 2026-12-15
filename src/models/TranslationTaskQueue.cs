using LiveCaptionsTranslator.utils;
using LiveCaptionsTranslator.Utils;

namespace LiveCaptionsTranslator.models
{
    public class TranslationTaskQueue
    {
        private readonly object _lock = new object();
        private readonly SemaphoreSlim _completionLock = new(1, 1);
        private readonly List<TranslationTask> tasks;

        private (string translatedText, bool isChoke) output;
        public (string translatedText, bool isChoke) Output => output;

        public TranslationTaskQueue()
        {
            tasks = new List<TranslationTask>();
            output = (string.Empty, false);
        }

        public void Enqueue(Func<CancellationToken, Task<(string, bool)>> worker, string originalText)
        {
            var newTranslationTask = new TranslationTask(worker, originalText, new CancellationTokenSource());
            lock (_lock)
            {
                tasks.Add(newTranslationTask);
            }
            // Run `OnTaskCompleted` when finished, and always release CTS on fault/cancel.
            newTranslationTask.Task.ContinueWith(
                task =>
                {
                    if (task.Status == TaskStatus.RanToCompletion)
                        return OnTaskCompleted(newTranslationTask);

                    lock (_lock)
                        tasks.Remove(newTranslationTask);
                    newTranslationTask.CTS.Dispose();
                    return Task.CompletedTask;
                });
        }

        private async Task OnTaskCompleted(TranslationTask translationTask)
        {
            List<CancellationTokenSource>? staleCts = null;
            lock (_lock)
            {
                var index = tasks.IndexOf(translationTask);
                if (index < 0)
                {
                    translationTask.CTS.Dispose();
                    return;
                }

                if (index > 0)
                {
                    staleCts = new List<CancellationTokenSource>(index);
                    for (int i = 0; i < index; i++)
                        staleCts.Add(tasks[i].CTS);
                }

                for (int i = index; i >= 0; i--)
                    tasks.RemoveAt(i);
            }

            if (staleCts != null)
            {
                foreach (var cts in staleCts)
                {
                    try { cts.Cancel(); } catch (ObjectDisposedException) { }
                }
            }

            translationTask.CTS.Dispose();

            output = translationTask.Task.Result;
            var translatedText = output.Item1;

            await _completionLock.WaitAsync();
            try
            {
                // Serialize IsOverwrite + Upsert + SQLite log so rapid completions don't duplicate active rows.
                bool isOverwrite = await Translator.IsOverwrite(translationTask.OriginalText);
                bool isFinal = !string.IsNullOrEmpty(translationTask.OriginalText) &&
                               Array.IndexOf(TextUtil.PUNC_EOS, translationTask.OriginalText[^1]) != -1;
                Translator.Caption?.UpsertSessionEntry(
                    translationTask.OriginalText, translatedText, isOverwrite, isFinal);
                if (Translator.Caption != null)
                    Translator.Caption.CurrentStatus =
                        Translator.LogOnlyFlag ? TranslatorStatus.Paused : TranslatorStatus.Listening;

                if (!isOverwrite)
                    await Translator.AddContexts();
                await Translator.Log(translationTask.OriginalText, translatedText, isOverwrite);
            }
            finally
            {
                _completionLock.Release();
            }
        }
    }

    public class TranslationTask
    {
        public Task<(string, bool)> Task { get; }
        public string OriginalText { get; }
        public CancellationTokenSource CTS { get; }

        public TranslationTask(Func<CancellationToken, Task<(string, bool)>> worker,
            string originalText, CancellationTokenSource cts)
        {
            Task = worker(cts.Token);
            OriginalText = originalText;
            CTS = cts;
        }
    }
}