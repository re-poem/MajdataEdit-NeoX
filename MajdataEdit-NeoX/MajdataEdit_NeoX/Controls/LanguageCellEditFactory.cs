using Avalonia.Controls;
using Avalonia.PropertyGrid.Controls;
using Avalonia.PropertyGrid.Controls.Factories;
using MajdataEdit_NeoX.Models.Setting;
using System;
using System.Collections.Generic;
using System.Text;

namespace MajdataEdit_NeoX.Controls;

internal class LanguageCellEditFactory : AbstractCellEditFactory
{
    public override Control? HandleNewProperty(PropertyCellContext context)
    {
        if (context.Property.Name != nameof(MajSetting.EditSetting.Language))
            return null;

        var comboBox = new ComboBox
        {
            ItemsSource = new[]
            {
                "zh-CN",
                "en-US",
            }
        };

        comboBox.SelectionChanged += (s, e) =>
        {
            if (comboBox.SelectedItem is string selectedLanguage)
            {
                SetAndRaise(context, comboBox, selectedLanguage);
            }
        };

        return comboBox;
    }

    public override bool HandlePropertyChanged(PropertyCellContext context)
    {
        var propertyDescriptor = context.Property;
        var target = context.Target;
        var control = context.CellEdit!;

        if (context.Property.Name != nameof(MajSetting.EditSetting.Language))
            return false;

        ValidateProperty(control, propertyDescriptor, target);

        if (control is ComboBox comboBox)
        {
            var selectedLanguage = (string)propertyDescriptor.GetValue(target)!;
            comboBox.SelectedItem = selectedLanguage;

            return true;
        }

        return false;
    }
}
