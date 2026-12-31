using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace MickCasa.App;

public partial class EditTagsWindow : Window
{
    private readonly ObservableCollection<string> tags;

    public EditTagsWindow(string itemName, IEnumerable<string> existing, IEnumerable<string> suggestions)
    {
        InitializeComponent();
        tags = new ObservableCollection<string>(existing);
        ItemName.Text = itemName;
        AssignedTags.ItemsSource = tags;
        TagInput.ItemsSource = suggestions;
    }

    internal string[] Tags => tags.ToArray();

    private void FocusTagInput(object sender, RoutedEventArgs e) => TagInput.Focus();

    private void OnTagInputKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || TagInput.IsDropDownOpen) return;
        e.Handled = true;
        AddTag(sender, e);
    }

    private void AddTag(object sender, RoutedEventArgs e)
    {
        string value = TagInput.Text.Trim();
        if (value.Length == 0) return;
        string? existing = tags.FirstOrDefault(tag => StringComparer.OrdinalIgnoreCase.Equals(tag, value));
        if (existing is null) tags.Add(value);
        AssignedTags.SelectedItem = existing ?? value;
        AssignedTags.ScrollIntoView(AssignedTags.SelectedItem);
        TagInput.SelectedIndex = -1;
        TagInput.Text = "";
        TagInput.Focus();
    }

    private void UpdateRemoveTagButton(object sender, SelectionChangedEventArgs e) =>
        RemoveTagButton.IsEnabled = AssignedTags.SelectedItems.Count > 0;

    private void RemoveTag(object sender, RoutedEventArgs e)
    {
        foreach (string tag in AssignedTags.SelectedItems.Cast<string>().ToArray()) tags.Remove(tag);
    }

    private void SaveTags(object sender, RoutedEventArgs e) => DialogResult = true;
}
