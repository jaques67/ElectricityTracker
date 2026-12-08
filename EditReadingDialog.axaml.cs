using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using ElectricityTracker.Models;
using ElectricityTracker.Services;

namespace ElectricityTracker;

/// <summary>
/// Edits one reading and updates it in the store. ShowDialog returns the updated reading, or null when cancelled.
/// </summary>
public partial class EditReadingDialog : Window
{
    private readonly ReadingRepository? _repository;
    private readonly ElectricityReading? _original;

    // Parameterless constructor for the XAML loader and designer.
    public EditReadingDialog()
    {
        InitializeComponent();
    }

    public EditReadingDialog(ReadingRepository repository, ElectricityReading reading) : this()
    {
        _repository = repository;
        _original = reading;
        DateInput.SelectedDate = reading.Date.ToDateTime(TimeOnly.MinValue);
        TimeInput.SelectedTime = reading.Time.ToTimeSpan();
        ReadingInput.Value = reading.Reading;
        NotesInput.Text = reading.Notes;
        Opened += (_, _) => ReadingInput.Focus();
    }

    private void OnSaveClick(object? sender, RoutedEventArgs e)
    {
        if (_repository is null || _original is null)
        {
            return;
        }

        if (!ElectricityReading.TryCreate(DateInput.SelectedDate, TimeInput.SelectedTime, ReadingInput.Value,
                NotesInput.Text, out var updated, out var error))
        {
            ShowError(error);
            return;
        }

        if (!_repository.TryUpdate(_original.Date, _original.Time, updated))
        {
            ShowError($"Another reading already exists for {updated.Date:yyyy-MM-dd} {updated.Time:HH:mm}. " +
                      "Choose a different date or time.");
            return;
        }

        Close(updated);
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(null);

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.IsVisible = true;
    }
}
