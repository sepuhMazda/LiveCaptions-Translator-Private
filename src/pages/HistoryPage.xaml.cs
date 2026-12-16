using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

using LiveCaptionsTranslator.models;
using LiveCaptionsTranslator.utils;
using TextBlock = System.Windows.Controls.TextBlock;

namespace LiveCaptionsTranslator
{
    public partial class HistoryPage : Page
    {
        public const int MIN_HEIGHT = 300;

        private int currentPage = 1;
        private int searchPage = 1;
        private int maxPage = 1;
        private int maxRowPerPage = 30;
        private int reloadPending;

        public string SearchText { get; set; } = string.Empty;

        public HistoryPage()
        {
            InitializeComponent();

            Loaded += async (s, e) =>
            {
                Translator.TranslationLogged -= OnTranslationLogged;
                Translator.TranslationLogged += OnTranslationLogged;
                await LoadHistory();
                if (!IsLoaded)
                    return;
                (App.Current.MainWindow as MainWindow)?.AutoHeightAdjust(minHeight: MIN_HEIGHT, maxHeight: MIN_HEIGHT);
            };
            Unloaded += (s, e) =>
            {
                HistoryDataGrid.ItemsSource = null;
                Translator.TranslationLogged -= OnTranslationLogged;
            };

            HistoryMaxRow.SelectionChanged += maxRow_SelectionChanged;
        }

        private void OnTranslationLogged()
        {
            if (Interlocked.Exchange(ref reloadPending, 1) == 1)
                return;

            Dispatcher.InvokeAsync(async () =>
            {
                Interlocked.Exchange(ref reloadPending, 0);
                if (IsLoaded)
                    await LoadHistory();
            }, System.Windows.Threading.DispatcherPriority.Background);
        }

        private async void PageDown_click(object sender, RoutedEventArgs e)
        {
            if (currentPage - 1 >= 1)
                currentPage--;
            await LoadHistory();
        }

        private async void PageUp_click(object sender, RoutedEventArgs e)
        {
            if (currentPage < maxPage)
                currentPage++;
            await LoadHistory();
        }

        private async void Delete_click(object sender, RoutedEventArgs e)
        {
            var dialogHostContainer = (Application.Current.MainWindow as MainWindow)?.DialogHostContainer;
            if (dialogHostContainer == null)
                return;

            string titleText = Application.Current?.TryFindResource("Loc.History.DeleteConfirmTitle") as string
                               ?? "Do you want to delete all history?";
            string bodyText = Application.Current?.TryFindResource("Loc.History.DeleteConfirmBody") as string
                              ?? "This operation cannot be undone!";
            string yesText = Application.Current?.TryFindResource("Loc.Common.Yes") as string ?? "Yes";
            string noText = Application.Current?.TryFindResource("Loc.Common.No") as string ?? "No";

            var dialog = new ContentDialog
            {
                Title = new TextBlock
                {
                    Text = titleText,
                    FontSize = 18,
                    FontWeight = FontWeights.Regular
                },
                Content = bodyText,
                PrimaryButtonText = yesText,
                CloseButtonText = noText,
                DefaultButton = ContentDialogButton.Close,
                DialogHost = dialogHostContainer,
                Padding = new Thickness(8, 4, 8, 8),
            };

            dialogHostContainer.Visibility = Visibility.Visible;
            ContentDialogResult result;
            try
            {
                result = await dialog.ShowAsync();
            }
            finally
            {
                dialogHostContainer.Visibility = Visibility.Collapsed;
            }

            if (result == ContentDialogResult.Primary)
            {
                try
                {
                    currentPage = 1;
                    await SQLiteHistoryLogger.ClearHistory();
                    await LoadHistory();
                }
                catch (Exception ex)
                {
                    LiveCaptionsTranslator.utils.AppError.NotifyOperator("History.Clear", ex, showSnackbar: true);
                }
            }
        }

        private async void maxRow_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (e.AddedItems.Count == 0 || e.AddedItems[0] is not ComboBoxItem item ||
                !int.TryParse(item.Tag?.ToString(), out int rows) || rows <= 0)
                return;

            maxRowPerPage = rows;

            await LoadHistory();

            if (currentPage > maxPage)
            {
                currentPage = maxPage;
                await LoadHistory();
            }
        }

        private async void Refresh_click(object sender, RoutedEventArgs e)
        {
            await LoadHistory();
        }

        private async void Export_click(object sender, RoutedEventArgs e)
        {
            SaveFileDialog saveFileDialog = new SaveFileDialog
            {
                Filter = "CSV (*.csv)|*.csv|Text Transcript (*.txt)|*.txt|SubRip Subtitle (*.srt)|*.srt",
                DefaultExt = ".csv",
                FileName = $"exported_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
            };

            if (saveFileDialog.ShowDialog() == true)
            {
                try
                {
                    string ext = System.IO.Path.GetExtension(saveFileDialog.FileName).ToLowerInvariant();
                    switch (ext)
                    {
                        case ".txt":
                            await SQLiteHistoryLogger.ExportToTXT(saveFileDialog.FileName);
                            break;
                        case ".srt":
                            await SQLiteHistoryLogger.ExportToSRT(saveFileDialog.FileName);
                            break;
                        default:
                            await SQLiteHistoryLogger.ExportToCSV(saveFileDialog.FileName);
                            break;
                    }
                    SnackbarHost.Show("Saved Success.", $"File saved to: {saveFileDialog.FileName}", SnackbarType.Success);
                }
                catch (Exception ex)
                {
                    AppError.Log("History.Export", ex);
                    SnackbarHost.Show("Save Failed", AppError.FormatUserMessage(ex), SnackbarType.Error, timeout: 4, closeButton: true);
                }
            }
        }

        private async void HistorySearchBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
        {
            string searchText = (sender as AutoSuggestBox)?.Text ?? "";

            // Clear search by Ctrl+A and Delete and Enter
            if (string.IsNullOrEmpty(searchText))
            {
                SearchText = string.Empty;
                currentPage = searchPage;
            }
            else // Submit search
            {
                if (string.IsNullOrEmpty(SearchText))
                {
                    searchPage = currentPage;
                }
                SearchText = (sender as AutoSuggestBox)?.Text;
                currentPage = 1;
            }
            await LoadHistory();
        }

        private async void HistorySearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
        {
            // Press X to clear search box
            if (args.Reason == AutoSuggestionBoxTextChangeReason.ProgrammaticChange)
            {
                if (!string.IsNullOrEmpty(SearchText))
                {
                    SearchText = string.Empty;
                    currentPage = searchPage;
                    await LoadHistory();
                }
            }
        }

        public async Task LoadHistory()
        {
            try
            {
                var data = await SQLiteHistoryLogger.LoadHistoryAsync(currentPage, maxRowPerPage, SearchText);
                List<TranslationHistoryEntry> history = data.Item1;

                maxPage = (data.Item2 > 0) ? data.Item2 : 1;

                await Dispatcher.InvokeAsync(() =>
                {
                    HistoryDataGrid.ItemsSource = history;
                    PageNumber.Text = currentPage.ToString() + "/" + maxPage.ToString();
                });
            }
            catch (Exception ex)
            {
                LiveCaptionsTranslator.utils.AppError.NotifyOperator("History.Load", ex, showSnackbar: true);
            }
        }
    }
}