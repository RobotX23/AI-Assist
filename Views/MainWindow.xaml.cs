
using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

using Microsoft.Web.WebView2.Core;

namespace WpfApp1
{
    /// <summary>
    /// Главное окно: подготавливает WebView2, запускает движок и координирует запросы пользователя.
    /// Флаги готовности, занятости и закрытия защищают обработчики интерфейса от повторных действий.
    /// </summary>
    public partial class MainWindow : Window
    {
        private readonly AIService aiService = new();

        private readonly AIEngineService engine = new();

        private readonly CancellationTokenSource
            startupCancellation = new();

        private bool engineStarting;

        private CancellationTokenSource? cancellation;

        private bool isBusy = false;
        private bool isReady = false;
        private bool isClosed = false;

        /// <summary>
        /// Создаёт элементы XAML. Длительная инициализация начинается в Loaded, чтобы не блокировать конструктор окна.
        /// </summary>
        public MainWindow()
        {
            InitializeComponent();
        }

        /// <summary>
        /// Создаёт пользовательские каталоги, загружает настройки, ограничивает WebView2 и запускает оба сервера.
        /// Доступ к поиску открывается после готовности моделей; async void применяется только как обработчик события WPF.
        /// </summary>
        private async void Window_Loaded(
            object sender,
            RoutedEventArgs e)
        {
            try
            {

                SettingsButton.IsEnabled = true;
                AppPaths.Initialize();
                SettingsService.Load();
                string dataFolder = Path.Combine(
                    Environment.GetFolderPath(
                        Environment.SpecialFolder
                            .LocalApplicationData),
                    "ProductAssistant",
                    "WebView2");

                Directory.CreateDirectory(dataFolder);

                var environment =
                    await CoreWebView2Environment
                        .CreateAsync(
                            userDataFolder: dataFolder);

                await AnswerView
                    .EnsureCoreWebView2Async(environment);

                string imagesPath = AppPaths.ImagesPath;

                Directory.CreateDirectory(imagesPath);

                // Виртуальный HTTPS-адрес отображает файлы из локальной папки Images.
                // Он не является внешним сайтом и позволяет выводить PNG без file://-ссылок.
                AnswerView.CoreWebView2
                    .SetVirtualHostNameToFolderMapping(
                        "knowledge.local",
                        imagesPath,
                        CoreWebView2HostResourceAccessKind
                            .DenyCors);

                var settings =
                    AnswerView.CoreWebView2.Settings;

                settings.IsScriptEnabled = false;
                settings.AreHostObjectsAllowed = false;
                settings.IsWebMessageEnabled = false;
                settings.AreDevToolsEnabled = false;

                settings.AreDefaultContextMenusEnabled =
                    false;

                AnswerView.CoreWebView2.NavigationStarting
                    += (s, args) =>
                    {
                        bool allowed =
                            args.Uri == "about:blank" ||
                            args.Uri.StartsWith(
                                "data:text/html",
                                StringComparison
                                    .OrdinalIgnoreCase);

                        args.Cancel = !allowed;
                    };

                AnswerView.CoreWebView2.NewWindowRequested
                    += (s, args) =>
                    {
                        args.Handled = true;
                    };

                AnswerView.CoreWebView2.DownloadStarting
                    += (s, args) =>
                    {
                        args.Cancel = true;
                    };

                ShowMarkdown("""
                    # Чем могу помочь?

                    Задайте вопрос о работе программы.

                    - Как создать отчёт?
                    - Как экспортировать данные?
                    - Как исправить ошибку PA-731?
                    """);


                engineStarting = true;

                try
                {
                    ShowMarkdown("""
        # Запуск локального ИИ

        Выполняется загрузка нейросетей.

        При первом запуске это может
        занять некоторое время.
        """);

                    var progress = new Progress<string>(
                        message =>
                        {
                            if (!isClosed)
                                StatusText.Text = message;
                        });

                    await engine.StartAsync(
                        progress,
                        startupCancellation.Token);
                }
                finally
                {
                    engineStarting = false;
                }

                ShowMarkdown("""
    # Чем могу помочь?

    Локальный искусственный интеллект
    готов к работе.

    Задайте вопрос о программе.
    """);


                isReady = true;

                AskButton.IsEnabled = true;

                KnowledgeButton.IsEnabled = true;

                SettingsButton.IsEnabled = true;

                StatusText.Text = "Готов к работе";

                QuestionBox.Focus();
            }
            catch (Exception ex)
            {
                StatusText.Text =
                    "Ошибка запуска приложения";

                MessageBox.Show(ex.Message);
            }
        }

        /// <summary>
        /// Проверяет ссылки на локальные изображения, преобразует Markdown и заменяет HTML в WebView2.
        /// После закрытия окна навигация не выполняется, чтобы не обращаться к освобождённому компоненту.
        /// </summary>
        private void ShowMarkdown(string markdown)
        {
            markdown = ImageValidationService.Validate(markdown);

            if (isClosed)
                return;

            string html =
                MarkdownService.ConvertToHtml(markdown);

            AnswerView.NavigateToString(html);
        }

        /// <summary>
        /// Одна кнопка запускает запрос либо отменяет текущий через CancellationTokenSource.
        /// </summary>
        private async void AskButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (isBusy)
            {
                cancellation?.Cancel();

                AskButton.IsEnabled = false;

                StatusText.Text =
                    "Остановка запроса...";

                return;
            }

            await AskQuestionAsync();
        }

        /// <summary>
        /// Позволяет задать вопрос клавишей Enter; повторный запрос отсекает общий метод AskQuestionAsync.
        /// </summary>
        private async void QuestionBox_KeyDown(
            object sender,
            KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;

                await AskQuestionAsync();
            }
        }

        /// <summary>
        /// Согласованно меняет доступность ввода, базы знаний и настроек, а также вид кнопки остановки.
        /// </summary>
        private void SetBusy(bool busy)
        {
            SettingsButton.IsEnabled =
    !busy && !engineStarting;

            KnowledgeButton.IsEnabled =
    !busy && isReady;

            isBusy = busy;

            QuestionBox.IsEnabled = !busy;

            AskButton.IsEnabled = isReady;

            AskButton.Content =
                busy ? "Остановить" : "Найти";

            AskButton.Background =
                new SolidColorBrush(
                    busy
                        ? Color.FromRgb(163, 59, 67)
                        : Color.FromRgb(146, 157, 255));

            AskButton.Foreground =
                busy
                    ? Brushes.White
                    : Brushes.Black;
        }

        /// <summary>
        /// Выполняет один запрос с общим таймером, накапливает текст и периодически обновляет интерфейс.
        /// При отмене сохраняет уже полученные части; finally возвращает элементы управления в рабочее состояние.
        /// </summary>
        private async Task AskQuestionAsync()
        {
            if (isBusy || !isReady || isClosed)
                return;

            string question =
                QuestionBox.Text.Trim();

            if (string.IsNullOrWhiteSpace(question))
                return;

            using var source =
                new CancellationTokenSource();

            cancellation = source;

            source.CancelAfter(
                TimeSpan.FromMinutes(
                    SettingsService.Current.TimeoutMinutes));

            CancellationToken token = source.Token;

            SetBusy(true);

            var answer = new StringBuilder();

            var timer = Stopwatch.StartNew();

            long lastUpdate = 0;

            try
            {
                StatusText.Text =
                    "Поиск информации в документации...";

                ShowMarkdown("""
                    ## Подготавливаю ответ...

                    Выполняется поиск по базе знаний.
                    """);

                await foreach (string part in
                    aiService.AskStreamAsync(
                        question, token))
                {
                    token.ThrowIfCancellationRequested();

                    answer.Append(part);

                    // Ограничение частоты снижает число полных NavigateToString во время
                    // генерации. Окончательный ответ выводится отдельно после завершения потока.
                    if (timer.ElapsedMilliseconds -
                        lastUpdate >= 500)
                    {
                        ShowMarkdown(
                            answer.ToString() + "\n\n▍");

                        StatusText.Text =
                            $"Генерация ответа... " +
                            $"{timer.Elapsed.TotalSeconds:F1} сек.";

                        lastUpdate =
                            timer.ElapsedMilliseconds;
                    }
                }

                ShowMarkdown(
                    answer.Length > 0
                        ? answer.ToString()
                        : "Нейросеть вернула пустой ответ.");


                StatusText.Text =
                    $"Ответ получен за " +
                    $"{timer.Elapsed.TotalSeconds:F1} сек.";
            }
            catch (OperationCanceledException)
            {
                if (!isClosed)
                {
                    ShowMarkdown(
                        answer.ToString() +
                        "\n\n---\n\n" +
                        "*Запрос остановлен или " +
                        "превышено время ожидания.*");

                    StatusText.Text =
                        "Запрос остановлен";
                }
            }
            catch (Exception ex)
            {
                if (!isClosed)
                {
                    ShowMarkdown(
                        answer.ToString() +
                        "\n\n## Ошибка генерации\n\n" +
                        "Проверьте LM Studio и базу знаний.");

                    StatusText.Text = ex.Message;
                }
            }
            finally
            {
                timer.Stop();

                cancellation = null;

                if (!isClosed)
                {
                    SetBusy(false);

                    QuestionBox.Focus();
                }
            }
        }


        /// <summary>
        /// Сигнализирует об отмене запуска и генерации, затем освобождает принадлежащие окну серверы и токены.
        /// </summary>
        protected override void OnClosed(EventArgs e)
        {
            isClosed = true;

            cancellation?.Cancel();

            // У запуска сервера и пользовательского запроса разные источники отмены:
            // остановка ответа не должна завершать сами локальные серверы.
            startupCancellation.Cancel();

            engine.Dispose();

            startupCancellation.Dispose();

            base.OnClosed(e);
        }



        /// <summary>
        /// Открывает модальное окно базы знаний только при готовом движке и отсутствии активного вопроса.
        /// </summary>
        private void KnowledgeButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (isBusy || !isReady)
                return;

            var window = new KnowledgeWindow
            {
                Owner = this
            };

            window.ShowDialog();
        }



        /// <summary>
        /// При незавершённом запуске сначала отменяет его и откладывает закрытие окна.
        /// Текущая реализация не вызывает Close повторно: это ограничение сценария закрытия во время запуска.
        /// </summary>
        protected override void OnClosing(
            System.ComponentModel.CancelEventArgs e)
        {
            if (engineStarting)
            {
                e.Cancel = true;

                startupCancellation.Cancel();

                StatusText.Text =
                    "Остановка запуска нейросетей...";

                return;
            }

            base.OnClosing(e);
        }


        /// <summary>
        /// Открывает настройки, затем перезапускает модели с сохранёнными параметрами.
        /// На время перезапуска ввод и управление базой блокируются, чтобы запрос не попал в остановленный сервер.
        /// </summary>
        private async void SettingsButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (isBusy || engineStarting || isClosed)
                return;

            if (AnswerView.CoreWebView2 == null)
            {
                MessageBox.Show(
                    "WebView2 не инициализирован.");
                return;
            }

            var window = new SettingsWindow
            {
                Owner = this
            };

            if (window.ShowDialog() != true)
                return;

            isReady = false;
            engineStarting = true;

            AskButton.IsEnabled = false;
            KnowledgeButton.IsEnabled = false;
            SettingsButton.IsEnabled = false;

            try
            {
                StatusText.Text =
                    "Перезапуск нейросетей...";

                ShowMarkdown("""
            # Применение настроек

            Выполняется перезапуск
            локальных нейросетей.
            """);

                engine.Stop();

                var progress = new Progress<string>(
                    message =>
                    {
                        if (!isClosed)
                            StatusText.Text = message;
                    });

                await engine.StartAsync(
                    progress,
                    startupCancellation.Token);

                isReady = true;

                ShowMarkdown("""
            # Настройки применены

            Локальный ИИ готов к работе.

            Задайте вопрос о программе.
            """);

                StatusText.Text = "Готов к работе";
            }
            catch (Exception ex)
            {
                ShowMarkdown("""
            # Ошибка запуска

            Не удалось загрузить нейросети.

            Откройте настройки и попробуйте
            уменьшить количество слоёв GPU
            или выбрать режим CPU.
            """);

                StatusText.Text = ex.Message;

                MessageBox.Show(
                    ex.Message,
                    "Ошибка запуска",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                engineStarting = false;

                AskButton.IsEnabled = isReady;
                KnowledgeButton.IsEnabled = isReady;
                SettingsButton.IsEnabled = true;
            }
        }


    }
}
