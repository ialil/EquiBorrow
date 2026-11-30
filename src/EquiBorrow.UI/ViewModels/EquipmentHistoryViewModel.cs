using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;
using EquiBorrow.Application;
using EquiBorrow.Domain;
using EquiBorrow.UI.Api;

namespace EquiBorrow.UI.ViewModels;

public sealed class EquipmentHistoryViewModel : BorrowingHistoryViewModelBase
{
    private readonly ApiClient _api;
    private readonly int _initialEquipmentId;
    private readonly CancellationTokenSource _lifetime = new();

    private Equipment? _selectedEquipment;
    private bool _isLoadingEquipment;
    private bool _suppressSelectionLoad;

    public EquipmentHistoryViewModel(ApiClient api, int initialEquipmentId = 0)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
        _initialEquipmentId = initialEquipmentId;

        EquipmentItems.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasEquipment));
        _ = LoadEquipmentAsync(_initialEquipmentId, _lifetime.Token);
    }

    public ObservableCollection<Equipment> EquipmentItems { get; } = new();

    public bool HasEquipment => EquipmentItems.Count > 0;

    public Equipment? SelectedEquipment
    {
        get => _selectedEquipment;
        set
        {
            if (Equals(_selectedEquipment, value))
                return;

            _selectedEquipment = value;
            OnPropertyChanged(nameof(SelectedEquipment));

            if (!_suppressSelectionLoad)
                _ = LoadSelectedEquipmentHistoryAsync();
        }
    }

    public bool IsLoadingEquipment
    {
        get => _isLoadingEquipment;
        private set
        {
            if (_isLoadingEquipment == value)
                return;

            _isLoadingEquipment = value;
            OnPropertyChanged(nameof(IsLoadingEquipment));
        }
    }

    protected override string EmptyStateMessage => SelectedEquipment is null
        ? "Select an equipment item to view borrowing history."
        : "No borrowing history for this equipment item.";

    protected override bool CanRetry => SelectedEquipment is not null;

    protected override void OnSelectionChanged()
    {
        RetryCommand.RaiseCanExecuteChanged();
        if (SelectedEquipment is null)
        {
            CancelHistoryLoad();
            Message = EmptyStateMessage;
            return;
        }

        StartHistoryLoad(
            ct => _api.GetEquipmentBorrowingsAsync(SelectedEquipment.Id, ct),
            BorrowingHistoryItemViewModel.ForEquipmentHistory);
    }

    protected override void Retry()
    {
        if (SelectedEquipment is not null)
            StartHistoryLoad(
                ct => _api.GetEquipmentBorrowingsAsync(SelectedEquipment.Id, ct),
                BorrowingHistoryItemViewModel.ForEquipmentHistory);
    }

    private async Task LoadSelectedEquipmentHistoryAsync()
    {
        try
        {
            OnSelectionChanged(); await Task.CompletedTask;
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
        }
    }

    private async Task LoadEquipmentAsync(int preferredEquipmentId, CancellationToken cancellationToken)
    {
        IsLoadingEquipment = true;
        try
        {
            var result = await _api.GetEquipmentAsync(availableOnly: false, cancellationToken);
            if (cancellationToken.IsCancellationRequested)
                return;

            if (result.Outcome != OperationOutcome.Success || result.Value is null)
            {
                EquipmentItems.Clear();
                SelectedEquipment = null;
                CancelHistoryLoad(); Message = result.Message;
                return;
            }

            EquipmentItems.Clear();
            Equipment? match = null;
            foreach (var equipment in result.Value)
            {
                EquipmentItems.Add(equipment);
                if (equipment.Id == preferredEquipmentId)
                    match = equipment;
            }

            if (match is null && EquipmentItems.Count > 0 && preferredEquipmentId == 0)
                match = EquipmentItems[0];

            _suppressSelectionLoad = true;
            SelectedEquipment = match;
            _suppressSelectionLoad = false;

            OnSelectionChanged();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        finally
        {
            _suppressSelectionLoad = false;
            if (!_lifetime.IsCancellationRequested)
                IsLoadingEquipment = false;
        }
    }

    public override void Dispose()
    {
        _lifetime.Cancel();
        _lifetime.Dispose();
        base.Dispose();
    }
}

