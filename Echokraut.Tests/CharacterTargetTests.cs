using System.Collections.Generic;
using Dalamud.Game;
using Dalamud.Game.ClientState.Objects.Enums;
using Echokraut.DataClasses;
using Echokraut.Helper.Functional;
using Xunit;

namespace Echokraut.Tests;

public class CharacterTargetTests
{
    private static NpcMapData Mapped(string name, ObjectKind kind = ObjectKind.EventNpc,
        ClientLanguage language = ClientLanguage.English) => new(kind) { Name = name, Language = language };

    private static VoiceMessage Line(NpcMapData speaker) => new() { Speaker = speaker, Text = "Hello." };

    [Fact]
    public void Resolve_NpcSpeaker_FindsTheMappedNpc()
    {
        var stored = Mapped("Alphinaud");

        var target = CharacterTarget.Resolve(Line(Mapped("Alphinaud")), [Mapped("Thancred"), stored], [Mapped("Alphinaud", ObjectKind.Pc)]);

        Assert.Same(stored, target.Npc);
        Assert.False(target.IsPlayer);
        Assert.Equal("Alphinaud", target.SpeakerName);
    }

    [Fact]
    public void Resolve_PlayerSpeaker_LooksOnlyAtMappedPlayers()
    {
        var player = Mapped("Some Player", ObjectKind.Pc);
        var line = Line(Mapped("Some Player", ObjectKind.Pc));

        var found = CharacterTarget.Resolve(line, [Mapped("Some Player")], [player]);
        var notFound = CharacterTarget.Resolve(line, [Mapped("Some Player")], []);

        Assert.Same(player, found.Npc);
        Assert.True(found.IsPlayer);
        Assert.Null(notFound.Npc);
        Assert.True(notFound.IsPlayer);
    }

    [Fact]
    public void Resolve_LanguageMustMatch()
    {
        var german = Mapped("Alphinaud", language: ClientLanguage.German);

        var target = CharacterTarget.Resolve(Line(Mapped("Alphinaud")), [german], []);

        Assert.Null(target.Npc);
    }

    [Fact]
    public void Resolve_Unresolved_KeepsTheSpeakerName()
    {
        var target = CharacterTarget.Resolve(Line(Mapped("Wandering Minstrel")), [Mapped("Thancred")], []);

        Assert.Equal(new CharacterTarget(null, false, "Wandering Minstrel"), target);
    }

    [Fact]
    public void Resolve_NoLineOrNoSpeaker_IsEmpty()
    {
        Assert.Equal(new CharacterTarget(null, false, null), CharacterTarget.Resolve(null, [Mapped("Alphinaud")], []));
        Assert.Equal(new CharacterTarget(null, false, null),
            CharacterTarget.Resolve(new VoiceMessage { Speaker = null!, Text = "x" }, [Mapped("Alphinaud")], []));
    }

    [Fact]
    public void Resolve_BlankSpeakerName_HasNoName()
    {
        var target = CharacterTarget.Resolve(Line(Mapped("  ")), new List<NpcMapData>(), []);

        Assert.Null(target.SpeakerName);
    }
}
