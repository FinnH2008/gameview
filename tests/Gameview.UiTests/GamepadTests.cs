using SDL;
using static SDL.SDL3;

namespace Gameview.UiTests;

/// <summary>Echter Weg durch SDL mit einem virtuellen Controller.</summary>
public sealed unsafe class GamepadTests
{
    [Theory]
    [InlineData(0x045e, 0x028e, GlyphSet.Xbox360, PadAction.Confirm)]
    [InlineData(0x045e, 0x0b12, GlyphSet.Xbox, PadAction.Confirm)] // Series X
    [InlineData(0x054c, 0x0ce6, GlyphSet.PlayStation, PadAction.Confirm)] // DualSense
    [InlineData(0x054c, 0x09cc, GlyphSet.Ps4, PadAction.Confirm)] // DualShock 4
    [InlineData(0x057e, 0x2009, GlyphSet.Switch, PadAction.Back)] // Switch Pro: unten liegt B
    public void Controller_wird_erkannt_und_bedient(int vendor, int product, GlyphSet kind, PadAction south)
    {
        using var pads = new Gamepads();
        Assert.True(pads.Ready);
        var desc = new SDL_VirtualJoystickDesc
        {
            version = (uint)sizeof(SDL_VirtualJoystickDesc), type = (ushort)SDL_JoystickType.SDL_JOYSTICK_TYPE_GAMEPAD,
            naxes = 6, nbuttons = 15, vendor_id = (ushort)vendor, product_id = (ushort)product
        };
        var id = SDL_AttachVirtualJoystick(&desc);
        Assert.True(id != 0, SDL_GetError());
        var joystick = SDL_OpenJoystick(id);
        var actions = new List<PadAction>();
        pads.Pressed += actions.Add;
        pads.Poll(true);
        Assert.Equal(kind, pads.Active);

        void Button(SDL_GamepadButton b, bool down) { SDL_SetJoystickVirtualButton(joystick, (int)b, down); pads.Poll(true); }
        Button(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_SOUTH, true);
        pads.Poll(true); // gehalten zählt nur einmal
        Button(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_SOUTH, false);
        Assert.Equal([south], actions);

        // Stick halten wiederholt die Richtung
        actions.Clear();
        SDL_SetJoystickVirtualAxis(joystick, 0, 32000);
        pads.Poll(true);
        Assert.Equal([PadAction.Right], actions);
        Thread.Sleep(450);
        pads.Poll(true);
        Assert.Equal([PadAction.Right, PadAction.Right], actions);
        SDL_SetJoystickVirtualAxis(joystick, 0, 0);
        pads.Poll(true);

        // Im Hintergrund kommt nur die Home-Taste durch
        actions.Clear();
        SDL_SetJoystickVirtualButton(joystick, (int)SDL_GamepadButton.SDL_GAMEPAD_BUTTON_EAST, true);
        SDL_SetJoystickVirtualButton(joystick, (int)SDL_GamepadButton.SDL_GAMEPAD_BUTTON_GUIDE, true);
        pads.Poll(false);
        Assert.Equal([PadAction.Home], actions);

        SDL_CloseJoystick(joystick);
        SDL_DetachVirtualJoystick(id);
    }

    private static readonly List<byte[]> Sent = [];
    private static (byte, byte, byte) _led;

    [System.Runtime.InteropServices.UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static SDLBool OnEffect(nint user, nint data, int size) { Sent.Add(new ReadOnlySpan<byte>((void*)data, size).ToArray()); return true; }

    [System.Runtime.InteropServices.UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static SDLBool OnLed(nint user, byte r, byte g, byte b) { _led = (r, g, b); return true; }

    [Fact]
    public void DualSense_bekommt_Licht_und_Trigger_und_wird_am_Ende_zurueckgesetzt()
    {
        Sent.Clear();
        var pads = new Gamepads();
        var desc = new SDL_VirtualJoystickDesc
        {
            version = (uint)sizeof(SDL_VirtualJoystickDesc), type = (ushort)SDL_JoystickType.SDL_JOYSTICK_TYPE_GAMEPAD,
            naxes = 6, nbuttons = 15, vendor_id = 0x054c, product_id = 0x0ce6, SendEffect = &OnEffect, SetLED = &OnLed
        };
        Assert.True(SDL_AttachVirtualJoystick(&desc) != 0, SDL_GetError());
        pads.Light = (1, 2, 3);
        pads.Triggers = Gameview.Core.TriggerMode.Bow;
        pads.Poll(true); pads.Poll(true);
        Assert.Equal((1, 2, 3), _led);
        Assert.Equal(Triggers.Report(Gameview.Core.TriggerMode.Bow), Assert.Single(Sent)); // nur einmal, nicht bei jeder Abfrage
        pads.Dispose();
        Assert.Equal(Triggers.Report(Gameview.Core.TriggerMode.Off), Sent[^1]);
    }

    [Fact]
    public void Trigger_Berichte_haben_den_Aufbau_der_DualSense()
    {
        foreach (var (mode, _, _) in Triggers.Choices)
        {
            var r = Triggers.Report(mode);
            Assert.Equal((47, 0x0C), (r.Length, r[0]));
            Assert.All(r[1..10].Concat(r[32..]), b => Assert.Equal(0, b)); // Vibration, Ton und Licht unberührt
        }
        // R2 bei "Bogen": Widerstand (0x21) in Zone 1 bis 9 mit Stärke 1,2,3,4,5,6,7,8,8, je drei Bit
        var force = Enumerable.Range(1, 9).Aggregate(0u, (f, i) => f | (uint)(Math.Min(i, 8) - 1) << 3 * i);
        Assert.Equal([0x21, 0xFE, 0x03, (byte)force, (byte)(force >> 8), (byte)(force >> 16), (byte)(force >> 24), 0, 0, 0, 0], Triggers.Report(Gameview.Core.TriggerMode.Bow)[10..21]);
        Assert.Equal(0x05, Triggers.Report(Gameview.Core.TriggerMode.Off)[10]);
    }
}
