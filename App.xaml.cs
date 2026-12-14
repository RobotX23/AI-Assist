using System.Configuration;
using System.Data;
using System.Windows;

namespace WpfApp1
{
    /// <summary>
    /// Корневой объект WPF-приложения. Стартовое окно задано в App.xaml через StartupUri.
    /// Загрузка моделей и подготовка интерфейса находятся в MainWindow, а не в конструкторе Application.
    /// </summary>
    public partial class App : Application
    {
    }

}
