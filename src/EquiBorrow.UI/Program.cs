using Avalonia;
using Avalonia.ReactiveUI;
using Microsoft.Extensions.DependencyInjection;
using EquiBorrow.Application.Interfaces;
using EquiBorrow.UI.Api;
using EquiBorrow.UI.ViewModels;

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
        var services = new ServiceCollection();

        // The desktop application is an HTTP client: no database, no EF Core, no connection string.
        var http = new HttpClient
        {
            BaseAddress = ApiSettings.ResolveBaseUri(),
            Timeout = TimeSpan.FromSeconds(15)
        };
        services.AddSingleton(new ApiClient(http));
        services.AddSingleton(TimeProvider.System);

        services.AddTransient<BorrowEquipmentService>();
        services.AddTransient<CheckOutMultipleEquipmentService>();
        services.AddTransient<ReturnEquipmentService>();
        services.AddTransient<RegisterStudentService>();
        services.AddTransient<RegisterEquipmentService>();
        services.AddTransient<UpdateStudentService>();
        services.AddTransient<UpdateEquipmentService>();
        services.AddTransient<ChangeStudentEligibilityService>();
        services.AddTransient<ListStudentsService>();
        services.AddTransient<ViewEquipmentCatalogService>();
        services.AddTransient<FindAvailableEquipmentService>();
        services.AddTransient<ViewActiveBorrowingsService>();
        services.AddTransient<SearchBorrowingsService>();
        services.AddTransient<ViewStudentBorrowingHistoryService>();
        services.AddTransient<ViewEquipmentBorrowingHistoryService>();
        services.AddSingleton<IInspectionService, ApiInspectionService>();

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
