using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using EquiBorrow.Application;
using EquiBorrow.Domain;
using EquiBorrow.UI.Api;

namespace EquiBorrow.UI.ViewModels;

public sealed class StudentHistoryViewModel : BorrowingHistoryViewModelBase
{
    private readonly ApiClient _api;
    private readonly int _initialStudentId;
    private readonly CancellationTokenSource _lifetime = new();

    private Student? _selectedStudent;
    private bool _isLoadingStudents;
    private bool _suppressSelectionLoad;

    public StudentHistoryViewModel(ApiClient api, int initialStudentId = 0)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
        _initialStudentId = initialStudentId;

        Students.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasStudents));
        _ = LoadStudentsAsync(_initialStudentId, _lifetime.Token);
    }

    public ObservableCollection<Student> Students { get; } = new();

    public bool HasStudents => Students.Count > 0;

    public Student? SelectedStudent
    {
        get => _selectedStudent;
        set
        {
            if (Equals(_selectedStudent, value))
                return;

            _selectedStudent = value;
            OnPropertyChanged(nameof(SelectedStudent));

            if (!_suppressSelectionLoad)
                _ = LoadSelectedStudentHistoryAsync();
        }
    }

    public bool IsLoadingStudents
    {
        get => _isLoadingStudents;
        private set
        {
            if (_isLoadingStudents == value)
                return;

            _isLoadingStudents = value;
            OnPropertyChanged(nameof(IsLoadingStudents));
        }
    }

    protected override string EmptyStateMessage => SelectedStudent is null
        ? "Select a student to view borrowing history."
        : "No borrowing history for this student.";

    protected override bool CanRetry => SelectedStudent is not null;

    protected override void OnSelectionChanged()
    {
        RetryCommand.RaiseCanExecuteChanged();
        if (SelectedStudent is null)
        {
            CancelHistoryLoad();
            Message = EmptyStateMessage;
            return;
        }

        StartHistoryLoad(
            ct => _api.GetStudentBorrowingsAsync(SelectedStudent.Id, ct),
            BorrowingHistoryItemViewModel.ForStudentHistory);
    }

    protected override void Retry()
    {
        if (SelectedStudent is not null)
            StartHistoryLoad(
                ct => _api.GetStudentBorrowingsAsync(SelectedStudent.Id, ct),
                BorrowingHistoryItemViewModel.ForStudentHistory);
    }

    private async Task LoadSelectedStudentHistoryAsync()
    {
        try
        {
            OnSelectionChanged(); await Task.CompletedTask;
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
        }
    }

    private async Task LoadStudentsAsync(int preferredStudentId, CancellationToken cancellationToken)
    {
        IsLoadingStudents = true;
        try
        {
            var result = await _api.GetStudentsAsync(null, cancellationToken);
            if (cancellationToken.IsCancellationRequested)
                return;

            if (result.Outcome != OperationOutcome.Success || result.Value is null)
            {
                Students.Clear();
                SelectedStudent = null;
                CancelHistoryLoad(); Message = result.Message;
                return;
            }

            Students.Clear();
            Student? match = null;
            foreach (var student in result.Value)
            {
                Students.Add(student);
                if (student.Id == preferredStudentId)
                    match = student;
            }

            if (match is null && Students.Count > 0 && preferredStudentId == 0)
                match = Students[0];

            _suppressSelectionLoad = true;
            SelectedStudent = match;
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
                IsLoadingStudents = false;
        }
    }

    public override void Dispose()
    {
        _lifetime.Cancel();
        _lifetime.Dispose();
        base.Dispose();
    }
}

