using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class NoteKeyTests
{
    [Theory]
    [InlineData("Game.Player::Heal(System.Int32)")]
    [InlineData("Game.Player::Heal()")]
    [InlineData("Game.Player::Set(System.String,System.Int32)")]
    public void MethodKeysEndWithParameterList(string key)
    {
        Assert.True(NoteKey.IsMethod(key));
        Assert.False(NoteKey.IsMember(key));
    }

    [Theory]
    [InlineData("Game.Player::health")]
    [InlineData("Game.Player::Health")]
    public void FieldAndPropertyKeysAreMembers(string key)
    {
        Assert.False(NoteKey.IsMethod(key));
        Assert.True(NoteKey.IsMember(key));
    }

    [Theory]
    [InlineData("Game.Player")]
    [InlineData("Game.Player/Inventory")]
    [InlineData("Game.Player`1<System.Int32>")]
    public void TypeKeysHaveNoMemberSeparator(string key)
    {
        Assert.False(NoteKey.IsMethod(key));
        Assert.False(NoteKey.IsMember(key));
    }
}
