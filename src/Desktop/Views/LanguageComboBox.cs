using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Margin.Desktop.Views;

public sealed class LanguageComboBox : ComboBox
{
    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonDown(e);
        // The popup has its own visual tree. Let its items, scrollbar and
        // outside-click dismissal keep the standard ComboBox behavior.
        if (e.Handled || !new Rect(RenderSize).Contains(e.GetPosition(this)) ||
            e.OriginalSource is not DependencyObject source || source != this && !IsAncestorOf(source))
            return;

        e.Handled = true;
        Focus();
        SetCurrentValue(IsDropDownOpenProperty, !IsDropDownOpen);
    }
}
