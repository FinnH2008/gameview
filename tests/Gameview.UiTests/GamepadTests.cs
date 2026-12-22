using SDL;
using static SDL.SDL3;

namespace Gameview.UiTests;

/// <summary>Echter Weg durch SDL mit einem virtuellen Controller.</summary>
public sealed unsafe class GamepadTests
{
    [Theory]
    [InlineData(0x045e, 0x028e, GlyphSet.Xbox, PadAction.Confirm)]
    [InlineData(0x054c, 0x0ce6, GlyphSet.PlayStation, PadAction.Confirm)] // DualSense
    [InlineData(0x054c, 0x09cc, GlyphSet.PlayStation, PadAction.Confirm)] // DualShock 4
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
}
