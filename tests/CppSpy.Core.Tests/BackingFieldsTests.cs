using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class BackingFieldsTests
{
    [Theory]
    [InlineData("<Health>k__BackingField", "Health")]
    [InlineData("<IsMuted>k__BackingField", "IsMuted")]
    public void AutoPropertyBackingFieldGivesThePropertyName(string field, string property) => Assert.Equal(property, BackingFields.PropertyName(field));

    [Theory]
    [InlineData("health")]
    [InlineData("<>k__BackingField")]
    [InlineData("<Health>k__BackingFieldX")]
    [InlineData("Health>k__BackingField")]
    public void OtherNamesGiveNothing(string field) => Assert.Null(BackingFields.PropertyName(field));
}
