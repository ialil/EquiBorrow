using System;
using System.Net.Http;
using Avalonia;
using Avalonia.ReactiveUI;
using EquiBorrow.UI.Api;
using EquiBorrow.UI.ViewModels;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace EquiBorrow.UI;

public static class Program
{
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .UseReactiveUI()
            .LogToTrace();

    public static void Main(string[] args)
    {
        System.IO.Directory.CreateDirectory("logs");

        var config = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: true, reloadOnChange: false)
            .AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: false)
            .Build();

        var baseUrl = Environment.GetEnvironmentVariable("EQUIBORROW_API_URL")
            ?? config["Api:BaseUrl"]
            ?? "http://localhost:5080/";

        if (!baseUrl.EndsWith("/"))
            baseUrl += "/";

        var services = new ServiceCollection();

        services.AddSingleton(_ => new HttpClient
        {
            BaseAddress = new Uri(baseUrl),
            Timeout = TimeSpan.FromSeconds(15)
        });
        services.AddSingleton<ApiClient>();
        services.AddSingleton<TimeProvider>(TimeProvider.System);

        services.AddTransient<MainViewModel>();
        services.AddTransient<StudentHistoryViewModel>();
        services.AddTransient<EquipmentHistoryViewModel>();
        services.AddTransient<Windows.StudentHistoryWindow>();
        services.AddTransient<Windows.EquipmentHistoryWindow>();
        services.AddTransient<BorrowingSearchViewModel>();
        services.AddTransient<Windows.BorrowingSearchWindow>();
        services.AddSingleton<Windows.BorrowingSearchWindowFactory>();
        services.AddTransient<CheckoutViewModel>();
        services.AddTransient<Windows.CheckoutWindow>();
        services.AddSingleton<Windows.HistoryWindowFactory>();
        services.AddSingleton<Windows.CheckoutWindowFactory>();
        services.AddTransient<MainWindow>();

        var serviceProvider = services.BuildServiceProvider();
        App.ServiceProvider = serviceProvider;

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }
}

