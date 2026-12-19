using Hearthsheet.Core.Domain;
using Hearthsheet.Presentation;

namespace Hearthsheet.Tests;

public class SpellPickerViewModelTests
{
    private static Character Of(string cls)
    {
        var c = new Character();
        c.Identity.Classes[0].Name = cls;
        return c;
    }

    private static SpellPickerRow Row(SpellPickerViewModel vm, string name) => vm.Rows.Single(r => r.Spell.Name == name);

    [Fact]
    public void Defaults_ToMyClasses()
    {
        var vm = new SpellPickerViewModel(Of("Wizard"));
        Assert.True(vm.MyClassesOnly);
        Assert.Contains(vm.Rows, r => r.Spell.Name == "Fireball");
        Assert.DoesNotContain(vm.Rows, r => r.Spell.Name == "Cure Wounds");
    }

    [Fact]
    public void NoCaster_ShowsAll_AndToggleStaysOff()
    {
        var vm = new SpellPickerViewModel(Of("Fighter"));
        Assert.False(vm.HasSpellLists);
        vm.MyClassesOnly = true;
        Assert.False(vm.MyClassesOnly);
        Assert.Contains(vm.Rows, r => r.Spell.Name == "Cure Wounds");
    }

    [Fact]
    public void Filters_LevelSchoolAndTrimmedSearch()
    {
        var vm = new SpellPickerViewModel(Of("Wizard")) { Level = 3, School = "Evocation", Search = "  FIRE " };
        Assert.Contains(vm.Rows, r => r.Spell.Name == "Fireball");
        Assert.All(vm.Rows, r => Assert.Equal((3, "Evocation"), (r.Spell.Level, r.Spell.School)));
        Assert.All(vm.Rows, r => Assert.Contains("fire", r.Spell.Name, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Add_CopiesSpell_ThenMarksRowAdded()
    {
        var c = Of("Wizard");
        var vm = new SpellPickerViewModel(c);
        var row = Row(vm, "Fireball");

        vm.Add.Execute(row);

        Assert.Single(c.Spellcasting.Spells, s => s.Name == "Fireball");
        Assert.True(row.AlreadyAdded);
        Assert.False(vm.Add.CanExecute(row));
        Assert.Equal("Added Fireball.", vm.LastAdded);
        vm.Add.Execute(row);
        Assert.Single(c.Spellcasting.Spells, s => s.Name == "Fireball");
    }

    [Fact]
    public void ExistingSpell_IsMarked()
    {
        var c = Of("Wizard");
        c.Spellcasting.Spells.Add(new Spell { Name = "fireball", Level = 3 });
        Assert.True(Row(new SpellPickerViewModel(c), "Fireball").AlreadyAdded);
    }

    [Fact]
    public void Rows_ShowLevelAndTags()
    {
        var vm = new SpellPickerViewModel(Of("Wizard"));
        Assert.Equal(("3rd", ""), (Row(vm, "Fireball").LevelText, Row(vm, "Fireball").Tags));
        Assert.Equal("Cantrip", Row(vm, "Fire Bolt").LevelText);
        Assert.Equal("C R", Row(vm, "Detect Magic").Tags);
    }
}
