using LiveCaptionsTranslator.utils;
using LiveCaptionsTranslator.Utils;

namespace LiveCaptionsTranslator.models
{
    public class TranslationTaskQueue
    {
        private readonly object _lock = new object();
        private readonly SemaphoreSlim _completionLock = new(1, 1);
        private readonly List<TranslationTask> tasks;
        private long _generation;

        private (string translatedText, bool isChoke) output;
        public (string translatedText, bool isChoke) Output => output;

        public TranslationTaskQueue()
        {
            tasks = new List<TranslationTask>();
            output = (string.Empty, false);
        }

        public void Reset()
        {
            List<CancellationTokenSource>? pendingCts = null;
            lock (_lock)
            {
                _generation++;
                if (tasks.Count > 0)
                {
                    pendingCts = new List<CancellationTokenSource>(tasks.Count);
                    foreach (var t in tasks)
                        pendingCts.Add(t.CTS);
                    tasks.Clear();
                }
                output = (string.Empty, false);
            }

            if (pendingCts != null)
            {
                foreach (var cts in pendingCts)
                {
                    try { cts.Cancel(); } catch (ObjectDisposedException) { }
                }
            }
        }

        public void Enqueue(Func<CancellationToken, Task<(string, bool)>> worker, string originalText)
        {
            var newTranslationTask = new TranslationTask(worker, originalText, new CancellationTokenSource());
            lock (_lock)
            {
                tasks.Add(newTranslationTask);
            }
            // Observe both worker faults and completion failures so errors always reach error.log and status never stalls.
            _ = newTranslationTask.Task.ContinueWith(
                async task =>
                {
                    if (task.Status == TaskStatus.RanToCompletion)
                    {
                        try
                        {
                            await OnTaskCompleted(newTranslationTask);
                        }
                        catch (Exception ex)
                        {
                            AppError.NotifyOperator("TranslationTaskQueue.OnTaskCompleted", ex);
                            if (Translator.Caption != null)
                                Translator.Caption.CurrentStatus = Translator.ResolveActiveIdleStatus();
                        }
                        return;
                    }

                    if (task.IsFaulted && task.Exception != null)
                        AppError.NotifyOperator("TranslationTaskQueue.Worker", task.Exception);

                    lock (_lock)
                        tasks.Remove(newTranslationTask);
                    newTranslationTask.CTS.Dispose();
                },
                TaskScheduler.Default).Unwrap();
        }

        private async Task OnTaskCompleted(TranslationTask translationTask)
        {
            List<CancellationTokenSource>? staleCts = null;
            long capturedGen;
            lock (_lock)
            {
                var index = tasks.IndexOf(translationTask);
                if (index < 0)
                {
                    translationTask.CTS.Dispose();
                    return;
                }

                capturedGen = _generation;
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

            await _completionLock.WaitAsync();
            try
            {
                lock (_lock)
                {
                    if (_generation != capturedGen)
                        return;
                    output = translationTask.Task.Result;
                }
                var translatedText = output.Item1;

                // Serialize IsOverwrite + Upsert + SQLite log so rapid completions don't duplicate active rows.
                bool isOverwrite = await Translator.IsOverwrite(translationTask.OriginalText);
                lock (_lock)
                {
                    if (_generation != capturedGen)
                        return;
                }

                bool isFinal = !string.IsNullOrEmpty(translationTask.OriginalText) &&
                               Array.IndexOf(TextUtil.PUNC_EOS, translationTask.OriginalText[^1]) != -1;
                Translator.Caption?.UpsertSessionEntry(
                    translationTask.OriginalText, translatedText, isOverwrite, isFinal);
                if (Translator.Caption != null)
                    Translator.Caption.CurrentStatus = Translator.ResolveActiveIdleStatus();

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