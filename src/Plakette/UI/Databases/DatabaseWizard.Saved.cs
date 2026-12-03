// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia.Controls;
using Plakette.Core.Data.Databases;
using Plakette.Core.Resources;

namespace Plakette.UI.Databases;

/// <summary>Seite „Name und Speichern“ einer gespeicherten Datenquelle (Seite <i>Datenquellen</i>).</summary>
internal sealed partial class DatabaseWizard
{
    private Control SavedPage()
    {
        var panel = new StackPanel();
        panel.Children.Add(DatabaseUi.Text(DatabaseStrings.Database_Saved_PageIntro));
        panel.Children.Add(Separator());
        if (string.IsNullOrWhiteSpace(SavedName)) SavedName = SuggestedSavedName();
        var name = new TextBox { Text = SavedName, MaxLength = SavedDataSources.MaxNameLength, Name = "SavedName" };
        DatabaseUi.OnEdited(name, _ => SavedName = (name.Text ?? "").Trim());
        panel.Children.Add(DatabaseUi.Labeled(DatabaseStrings.Database_Saved_Name, name, DatabaseStrings.Database_Saved_NameHint));
        var description = new TextBox { Text = SavedDescription, AcceptsReturn = true, Height = 70, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        DatabaseUi.OnEdited(description, _ => SavedDescription = description.Text ?? "");
        panel.Children.Add(DatabaseUi.Labeled(DatabaseStrings.Database_Saved_Description, description));
        var fieldName = new TextBox { Text = Source.Name, PlaceholderText = DatabaseSchema.DatabaseNameFor(SavedName, new HashSet<string>(StringComparer.OrdinalIgnoreCase)) };
        DatabaseUi.OnEdited(fieldName, _ => Source.Name = (fieldName.Text ?? "").Trim());
        var example = SqlQueryBuilder.AllFields(Source).FirstOrDefault(f => f.Include)?.Name ?? DatabaseStrings.Database_Saved_ExampleField;
        panel.Children.Add(DatabaseUi.Labeled(DatabaseStrings.Database_Saved_FieldName, fieldName,
            string.Format(CultureInfo.CurrentCulture, DatabaseStrings.Database_Saved_FieldNameHint,
                Core.Data.Template.Placeholder((string.IsNullOrWhiteSpace(Source.Name) ? fieldName.PlaceholderText : Source.Name) + "." + example))));
        panel.Children.Add(Hint(DatabaseStrings.Database_Saved_SecretsHint));
        return panel;
    }
}
