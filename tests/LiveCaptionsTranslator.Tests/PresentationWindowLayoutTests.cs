using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using LiveCaptionsTranslator.models;
using LiveCaptionsTranslator.Utils;
using Xunit;

namespace LiveCaptionsTranslator.Tests
{
    [Collection("SQLiteSequential")]
    public sealed class PresentationWindowLayoutTests
    {
        [Fact]
        public void UnifiedTv_ActiveSentenceRevisions_NeverMoveHistoryOrPumpFontSizes_AndWrapLongSourceText()
        {
            RunOnSta(() =>
            {
                var setting = Translator.Setting!;
                var caption = Caption.GetInstance();
                bool prevTwoWay = setting.TwoWay.Enabled;
                int prevFontSize = setting.TvWindow.FontSize;
                bool prevAutoScale = setting.TvWindow.AutoScale4K;
                bool prevShowSource = setting.TvWindow.ShowSourceText;
                int prevMaxHistory = setting.TvWindow.MaxHistoryItems;

                PresentationWindow? window = null;
                try
                {
                    setting.TwoWay.Enabled = false;
                    setting.TvWindow.FontSize = 64;
                    setting.TvWindow.AutoScale4K = false;
                    setting.TvWindow.ShowSourceText = true;
                    setting.TvWindow.MaxHistoryItems = 4;
                    caption.ClearSessionFeed();

                    caption.UpsertSessionEntry("Good morning everyone.", "Selamat pagi semuanya.", isOverwrite: false, isFinal: true);
                    caption.UpsertSessionEntry("Welcome to the annual conference.", "Selamat datang di konferensi tahunan.", isOverwrite: false, isFinal: true);
                    caption.UpsertSessionEntry("Today we discuss", "Hari ini kita membahas", isOverwrite: false, isFinal: false);

                    window = new PresentationWindow();
                    var root = LayoutHeadless(window, 1920, 1080);

                    Assert.Equal(2, window.HistoryEntries.Count);
                    Assert.Same(caption.SessionFeed[2], window.ActiveEntry);

                    var h0 = GetItemContainer(window.TvHistoryItems, 0);
                    var h1 = GetItemContainer(window.TvHistoryItems, 1);
                    double h0InitialY = h0.TranslatePoint(new Point(0, 0), root).Y;
                    double h1InitialY = h1.TranslatePoint(new Point(0, 0), root).Y;
                    double activeLine1InitialY = window.TvActiveTranslatedText.TranslatePoint(new Point(0, 0), root).Y;
                    double initialActiveFont = (double)window.Resources["TvActiveFontSize"];
                    double initialHistoryFont = (double)window.Resources["TvHistoryFontSize"];
                    double singleLineSourceH = window.TvActiveSourceText.ActualHeight;
                    Assert.True(singleLineSourceH > 20);

                    // 1. Expand active translation from 1 line -> 3 lines: History Y and Line-1 Active Y must move 0.00 px.
                    caption.UpsertSessionEntry(
                        "Today we discuss our roadmap",
                        "Hari ini kita membahas peta jalan produk secara menyeluruh bersama seluruh tim lintas divisi agar target kuartal depan tercapai tepat waktu.",
                        isOverwrite: true,
                        isFinal: false);
                    FlushLayout(window, root);

                    Assert.Equal(h0InitialY, h0.TranslatePoint(new Point(0, 0), root).Y, precision: 2);
                    Assert.Equal(h1InitialY, h1.TranslatePoint(new Point(0, 0), root).Y, precision: 2);
                    Assert.Equal(activeLine1InitialY, window.TvActiveTranslatedText.TranslatePoint(new Point(0, 0), root).Y, precision: 2);
                    Assert.Equal(initialActiveFont, (double)window.Resources["TvActiveFontSize"]);
                    Assert.Equal(initialHistoryFont, (double)window.Resources["TvHistoryFontSize"]);

                    // 2. Long SourceText must wrap within viewport width (never clip horizontally), and shrinking SourceText/TranslatedText on ASR correction must NOT bounce TranslatedText upward.
                    caption.UpsertSessionEntry(
                        "Today we are going to discuss every single engineering milestone and infrastructure migration detail planned for our third quarter global rollout across regions",
                        "Hari ini kita akan membahas seluruh pencapaian rekayasa dan detail migrasi infrastruktur untuk peluncuran kuartal ketiga.",
                        isOverwrite: true,
                        isFinal: false);
                    FlushLayout(window, root);

                    Assert.True(window.TvActiveSourceText.ActualHeight > singleLineSourceH * 1.6,
                        $"Expected long SourceText to wrap to >=2 lines, but height was {window.TvActiveSourceText.ActualHeight} vs 1-line {singleLineSourceH}.");
                    Assert.True(window.TvActiveSourceText.ActualWidth <= 1800);
                    double translatedYAfter2LineSource = window.TvActiveTranslatedText.TranslatePoint(new Point(0, 0), root).Y;

                    // ASR revises and shortens both SourceText (back to 1 line) and TranslatedText (back to 1 line).
                    caption.UpsertSessionEntry(
                        "Today we discuss Q3 rollout.",
                        "Hari ini kita bahas peluncuran Q3.",
                        isOverwrite: true,
                        isFinal: true);
                    FlushLayout(window, root);

                    Assert.Equal(h0InitialY, h0.TranslatePoint(new Point(0, 0), root).Y, precision: 2);
                    Assert.Equal(h1InitialY, h1.TranslatePoint(new Point(0, 0), root).Y, precision: 2);
                    Assert.Equal(translatedYAfter2LineSource, window.TvActiveTranslatedText.TranslatePoint(new Point(0, 0), root).Y, precision: 2);

                    // 3. Extreme multi-line overflow scrolls internally inside Live Deck while History STILL moves 0.00 px.
                    string hugeTranslation = string.Join(" ", Enumerable.Repeat(
                        "Kalimat monolog sangat panjang tanpa jeda titik sama sekali untuk menguji batas luapan kotak aktif di layar televisi besar.", 5));
                    caption.UpsertSessionEntry("Long monologue", hugeTranslation, isOverwrite: true, isFinal: false);
                    FlushLayout(window, root);

                    Assert.Equal(h0InitialY, h0.TranslatePoint(new Point(0, 0), root).Y, precision: 2);
                    Assert.Equal(h1InitialY, h1.TranslatePoint(new Point(0, 0), root).Y, precision: 2);
                    Assert.True(window.TvActiveScrollViewer.ScrollableHeight > 0);
                    Assert.True(window.TvActiveScrollViewer.VerticalOffset > 0);

                    // 4. Starting the next sentence graduates the huge monologue to History (trimming older items so viewport isn't overstuffed)
                    //    and resets Live Deck scroll & source high-water mark; a subsequent normal turn keeps multiple history items.
                    caption.UpsertSessionEntry("Next question.", "Pertanyaan berikutnya.", isOverwrite: false, isFinal: true);
                    window.SyncVisibleEntries(allowAnimation: false);
                    FlushLayout(window, root);

                    Assert.Single(window.HistoryEntries);
                    Assert.Same(caption.SessionFeed[2], window.HistoryEntries[0]);
                    Assert.Same(caption.SessionFeed[3], window.ActiveEntry);
                    Assert.Equal(0, window.TvActiveScrollViewer.VerticalOffset, precision: 2);
                    Assert.True(window.TvActiveSourceRow.MinHeight < singleLineSourceH * 1.4);

                    caption.UpsertSessionEntry("Thank you.", "Terima kasih.", isOverwrite: false, isFinal: true);
                    window.SyncVisibleEntries(allowAnimation: false);
                    FlushLayout(window, root);

                    Assert.Same(caption.SessionFeed[3], window.HistoryEntries[^1]);
                    Assert.Same(caption.SessionFeed[4], window.ActiveEntry);
                }
                finally
                {
                    window?.Close();
                    caption.ClearSessionFeed();
                    setting.TwoWay.Enabled = prevTwoWay;
                    setting.TvWindow.FontSize = prevFontSize;
                    setting.TvWindow.AutoScale4K = prevAutoScale;
                    setting.TvWindow.ShowSourceText = prevShowSource;
                    setting.TvWindow.MaxHistoryItems = prevMaxHistory;
                }
            });
        }

        [Fact]
        public void SplitBilingual5050_AlignsPairedRows_UpdatesInterimPreviewInPlace_AndHandlesDiscardCleanly()
        {
            RunOnSta(() =>
            {
                var setting = Translator.Setting!;
                var caption = Caption.GetInstance();
                bool prevTwoWay = setting.TwoWay.Enabled;
                string prevLangA = setting.TwoWay.LanguageA;
                string prevLangB = setting.TwoWay.LanguageB;
                var prevTvLayout = setting.TvWindow.TwoWayLayout;
                int prevFontSize = setting.TvWindow.FontSize;
                bool prevAutoScale = setting.TvWindow.AutoScale4K;

                PresentationWindow? window = null;
                try
                {
                    setting.TwoWay.Enabled = true;
                    setting.TwoWay.LanguageA = "zh-CN";
                    setting.TwoWay.LanguageB = "id-ID";
                    setting.TvWindow.TwoWayLayout = TvTwoWayLayoutMode.SplitBilingual5050;
                    setting.TvWindow.FontSize = 64;
                    setting.TvWindow.AutoScale4K = false;
                    caption.ClearSessionFeed();

                    // Turn 1: 1-line Mandarin vs 3-line verbose Indonesian (used to desynchronize subsequent rows!).
                    caption.UpsertSessionEntry(
                        "你好，今天我们讨论预算。",
                        "Halo semuanya, pada pertemuan pagi hari ini kita akan mendiskusikan seluruh rincian rencana anggaran tahunan secara mendalam bersama tiap divisi.",
                        isOverwrite: false,
                        isFinal: true,
                        SpeakerSide.SpeakerA,
                        "zh-CN",
                        "id-ID");

                    // Turn 2: Speaker B responds.
                    caption.UpsertSessionEntry(
                        "Baik, dokumen sudah kami siapkan sejak kemarin.",
                        "好的，文件我们昨天已经准备好了。",
                        isOverwrite: false,
                        isFinal: true,
                        SpeakerSide.SpeakerB,
                        "id-ID",
                        "zh-CN");

                    // Turn 3 (Active): Progressive preview ("…") arrives first.
                    caption.UpsertSessionEntry(
                        "太好了，我们开始吧。",
                        "…",
                        isOverwrite: false,
                        isFinal: false,
                        SpeakerSide.SpeakerA,
                        "zh-CN",
                        "id-ID");

                    window = new PresentationWindow();
                    var root = LayoutHeadless(window, 1920, 1080);

                    Assert.Equal(Visibility.Visible, window.TvSplitGrid.Visibility);
                    Assert.Equal(Visibility.Collapsed, window.TvUnifiedGrid.Visibility);
                    Assert.Equal(2, window.HistoryEntries.Count);

                    // Left header (Language B) uses Speaker B brush; Right header (Language A) uses Speaker A accent brush.
                    Assert.Equal(
                        ((SolidColorBrush)window.Resources["TvSpeakerBBrush"]).Color,
                        ((SolidColorBrush)window.TvSplitLeftHeader.Foreground).Color);
                    Assert.Equal(
                        ((SolidColorBrush)window.Resources["TvAccentBrush"]).Color,
                        ((SolidColorBrush)window.TvSplitRightHeader.Foreground).Color);

                    // Both Turn 0 and Turn 1 must align horizontally row-for-row across Left and Right columns.
                    var row0 = GetItemContainer(window.TvSplitHistoryItems, 0);
                    var row1 = GetItemContainer(window.TvSplitHistoryItems, 1);
                    var row1Texts = FindDescendants<TextBlock>(row1);
                    Assert.Equal(2, row1Texts.Count);
                    double row1LeftY = row1Texts[0].TranslatePoint(new Point(0, 0), root).Y;
                    double row1RightY = row1Texts[1].TranslatePoint(new Point(0, 0), root).Y;
                    Assert.Equal(row1LeftY, row1RightY, precision: 1);

                    double row0InitialY = row0.TranslatePoint(new Point(0, 0), root).Y;
                    double row1InitialY = row1.TranslatePoint(new Point(0, 0), root).Y;

                    Assert.Equal("…", window.TvSplitLeftActiveText.Text);
                    Assert.Equal("太好了，我们开始吧。", window.TvSplitRightActiveText.Text);

                    // Overwrite interim "…" in-place with multi-line translation: Split Live Deck updates immediately & History stays at 0.00 px delta.
                    caption.UpsertSessionEntry(
                        "太好了，我们开始吧。",
                        "Bagus sekali, mari kita langsung mulai pembahasan sesi pertama sekarang juga bersama seluruh peserta.",
                        isOverwrite: true,
                        isFinal: true,
                        SpeakerSide.SpeakerA,
                        "zh-CN",
                        "id-ID");
                    FlushLayout(window, root);

                    Assert.Equal(
                        "Bagus sekali, mari kita langsung mulai pembahasan sesi pertama sekarang juga bersama seluruh peserta.",
                        window.TvSplitLeftActiveText.Text);
                    Assert.Equal(row0InitialY, row0.TranslatePoint(new Point(0, 0), root).Y, precision: 2);
                    Assert.Equal(row1InitialY, row1.TranslatePoint(new Point(0, 0), root).Y, precision: 2);

                    // Discarding a failed Turn 4 interim preview restores Turn 3 to ActiveEntry without duplicating Turn 3 in HistoryEntries.
                    caption.UpsertSessionEntry("噪音", "…", isOverwrite: false, isFinal: false, SpeakerSide.SpeakerA, "zh-CN", "id-ID");
                    window.SyncVisibleEntries(allowAnimation: false);
                    Assert.Equal(3, window.HistoryEntries.Count);

                    caption.DiscardLastInterimEntry();
                    window.SyncVisibleEntries(allowAnimation: false);
                    FlushLayout(window, root);

                    Assert.Equal(2, window.HistoryEntries.Count);
                    Assert.DoesNotContain(window.ActiveEntry!, window.HistoryEntries);
                    Assert.Equal("太好了，我们开始吧。", window.ActiveEntry!.SourceText);
                }
                finally
                {
                    window?.Close();
                    caption.ClearSessionFeed();
                    setting.TwoWay.Enabled = prevTwoWay;
                    setting.TwoWay.LanguageA = prevLangA;
                    setting.TwoWay.LanguageB = prevLangB;
                    setting.TvWindow.TwoWayLayout = prevTvLayout;
                    setting.TvWindow.FontSize = prevFontSize;
                    setting.TvWindow.AutoScale4K = prevAutoScale;
                }
            });
        }

        [Fact]
        public void ViewportFitting_TrimsOldestHistoryAt140pt_AndRestoresWhenFontShrinks()
        {
            RunOnSta(() =>
            {
                var setting = Translator.Setting!;
                var caption = Caption.GetInstance();
                bool prevTwoWay = setting.TwoWay.Enabled;
                int prevFontSize = setting.TvWindow.FontSize;
                bool prevAutoScale = setting.TvWindow.AutoScale4K;
                int prevMaxHistory = setting.TvWindow.MaxHistoryItems;

                PresentationWindow? window = null;
                try
                {
                    setting.TwoWay.Enabled = false;
                    setting.TvWindow.FontSize = 140;
                    setting.TvWindow.AutoScale4K = false;
                    setting.TvWindow.MaxHistoryItems = 4;
                    caption.ClearSessionFeed();

                    for (int i = 1; i <= 4; i++)
                    {
                        caption.UpsertSessionEntry(
                            $"Sentence number {i} spoken clearly on stage.",
                            $"Kalimat nomor {i} yang diucapkan dengan jelas di atas panggung utama.",
                            isOverwrite: false,
                            isFinal: true);
                    }

                    window = new PresentationWindow();
                    var root = LayoutHeadless(window, 1920, 1080);

                    Assert.Equal(140.0, (double)window.Resources["TvActiveFontSize"]);
                    Assert.True(window.HistoryEntries.Count < 3,
                        $"At 140pt on 1080p, oldest history should trim to fit viewport, got Count={window.HistoryEntries.Count}.");
                    Assert.True(window.TvHistoryItems.ActualHeight <= window.TvHistoryScrollViewer.ViewportHeight + 1.0 || window.HistoryEntries.Count <= 1);

                    // Shrinking font to 48pt restores all 3 history items cleanly.
                    setting.TvWindow.FontSize = 48;
                    window.ApplyTvSettings();
                    FlushLayout(window, root);

                    Assert.Equal(48.0, (double)window.Resources["TvActiveFontSize"]);
                    Assert.Equal(3, window.HistoryEntries.Count);
                }
                finally
                {
                    window?.Close();
                    caption.ClearSessionFeed();
                    setting.TwoWay.Enabled = prevTwoWay;
                    setting.TvWindow.FontSize = prevFontSize;
                    setting.TvWindow.AutoScale4K = prevAutoScale;
                    setting.TvWindow.MaxHistoryItems = prevMaxHistory;
                }
            });
        }

        private static FrameworkElement LayoutHeadless(PresentationWindow window, double width, double height)
        {
            var root = (FrameworkElement)window.Content;
            FlushLayout(window, root, width, height);
            window.FitHistoryToViewport();
            FlushLayout(window, root, width, height);
            return root;
        }

        private static void FlushLayout(PresentationWindow window, FrameworkElement root, double width = 1920, double height = 1080)
        {
            root.Measure(new Size(width, height));
            root.Arrange(new Rect(0, 0, width, height));
            root.UpdateLayout();
            DrainDispatcher();
            root.Measure(new Size(width, height));
            root.Arrange(new Rect(0, 0, width, height));
            root.UpdateLayout();
        }

        private static FrameworkElement GetItemContainer(ItemsControl itemsControl, int index)
        {
            itemsControl.UpdateLayout();
            var container = itemsControl.ItemContainerGenerator.ContainerFromIndex(index) as FrameworkElement;
            Assert.NotNull(container);
            return container!;
        }

        private static List<T> FindDescendants<T>(DependencyObject root) where T : DependencyObject
        {
            var list = new List<T>();
            int count = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is T match)
                    list.Add(match);
                list.AddRange(FindDescendants<T>(child));
            }
            return list;
        }

        private static void DrainDispatcher()
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(
                DispatcherPriority.ContextIdle,
                new DispatcherOperationCallback(_ =>
                {
                    frame.Continue = false;
                    return null;
                }),
                null);
            Dispatcher.PushFrame(frame);
        }

        private static void RunOnSta(Action action)
        {
            Exception? captured = null;
            var thread = new Thread(() =>
            {
                try
                {
                    action();
                }
                catch (Exception ex)
                {
                    captured = ex;
                }
                finally
                {
                    Dispatcher.CurrentDispatcher.InvokeShutdown();
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();

            if (captured != null)
                ExceptionDispatchInfo.Capture(captured).Throw();
        }
    }
}
