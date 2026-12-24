using System;
using System.Linq;
using System.Reflection;
using System.Windows;
using VentoyToolkitSetup.Wpf.ViewModels;
using Xunit;

namespace ForgerEMS.Wpf.Tests;

public sealed class SharedBrushTests
{
    [Fact]
    public void SharedBrushes_AreFrozen_SoAnyThreadCanBindThem()
    {
        // An unfrozen static brush belongs to the thread that first touched the type.
        var shared = typeof(MainViewModel)
            .GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
            .Where(field => typeof(Freezable).IsAssignableFrom(field.FieldType))
            .ToList();

        Assert.NotEmpty(shared);
        Assert.All(shared, field => Assert.True(((Freezable)field.GetValue(null)!).IsFrozen, field.Name));
    }
}
