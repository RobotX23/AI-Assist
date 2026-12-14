
using System;
using System.Globalization;
using System.Windows;

namespace WpfApp1
{
    /// <summary>
    /// Редактирует копию текущих параметров в полях окна. Сохранение выполняет SettingsService.
    /// Сам перезапуск движка после подтверждения выполняется главным окном.
    /// </summary>
    public partial class SettingsWindow : Window
    {
        /// <summary>
        /// Создаёт элементы окна и показывает текущие сохранённые значения.
        /// </summary>
        public SettingsWindow()
        {
            InitializeComponent();

            FillFields(
                SettingsService.Current);
        }

        /// <summary>
        /// Переносит параметры в поля ввода; дробные числа выводит в независимом от языка Windows формате.
        /// </summary>
        private void FillFields(AppSettings s)
        {
            UseGpuBox.IsChecked = s.UseGpu;

            GpuDeviceBox.Text = s.GpuDevice;

            GpuLayersBox.Text =
                s.GpuLayers.ToString();

            ContextSizeBox.Text =
                s.ContextSize.ToString();

            BatchSizeBox.Text =
                s.BatchSize.ToString();

            MicroBatchSizeBox.Text =
                s.MicroBatchSize.ToString();

            MaxTokensBox.Text =
                s.MaxTokens.ToString();

            TemperatureBox.Text =
                s.Temperature.ToString(
                    CultureInfo.InvariantCulture);

            TimeoutBox.Text =
                s.TimeoutMinutes.ToString();

            ThresholdBox.Text =
                s.SimilarityThreshold.ToString(
                    CultureInfo.InvariantCulture);

            TopKBox.Text =
                s.TopK.ToString();
        }

        /// <summary>
        /// Разрешает точку и запятую как десятичный разделитель, затем выполняет разбор через InvariantCulture.
        /// </summary>
        private static double ReadDouble(
            string value)
        {
            return double.Parse(
                value.Trim().Replace(',', '.'),
                CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Собирает параметры из полей и сохраняет их только после успешной проверки.
        /// DialogResult сообщает главному окну, что настройки приняты и серверы следует перезапустить.
        /// </summary>
        private void SaveButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            try
            {
                var settings = new AppSettings
                {
                    UseGpu =
                        UseGpuBox.IsChecked == true,

                    GpuDevice =
                        GpuDeviceBox.Text.Trim(),

                    GpuLayers =
                        int.Parse(GpuLayersBox.Text),

                    ContextSize =
                        int.Parse(ContextSizeBox.Text),

                    BatchSize =
                        int.Parse(BatchSizeBox.Text),

                    MicroBatchSize =
                        int.Parse(MicroBatchSizeBox.Text),

                    MaxTokens =
                        int.Parse(MaxTokensBox.Text),

                    Temperature =
                        ReadDouble(TemperatureBox.Text),

                    TimeoutMinutes =
                        int.Parse(TimeoutBox.Text),

                    SimilarityThreshold =
                        ReadDouble(ThresholdBox.Text),

                    TopK =
                        int.Parse(TopKBox.Text)
                };

                SettingsService.Save(settings);

                DialogResult = true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Проверьте введённые параметры.\n\n" +
                    ex.Message,
                    "Ошибка настроек",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }

        /// <summary>
        /// Заполняет поля значениями по умолчанию без немедленного изменения файла настроек.
        /// </summary>
        private void ResetButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            FillFields(new AppSettings());
        }

        /// <summary>
        /// Закрывает окно без сохранения отредактированных полей.
        /// </summary>
        private void CancelButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            DialogResult = false;
        }
    }
}
