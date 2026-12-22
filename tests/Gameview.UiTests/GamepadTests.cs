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

    [Fact]
    public void Bewegung_Trigger_und_Touchfeld_kommen_an()
    {
        using var pads = new Gamepads();
        var sensors = stackalloc SDL_VirtualJoystickSensorDesc[2];
        sensors[0] = new() { type = SDL_SensorType.SDL_SENSOR_GYRO, rate = 250 };
        sensors[1] = new() { type = SDL_SensorType.SDL_SENSOR_ACCEL, rate = 250 };
        var touch = new SDL_VirtualJoystickTouchpadDesc { nfingers = 2 };
        var desc = new SDL_VirtualJoystickDesc
        {
            version = (uint)sizeof(SDL_VirtualJoystickDesc), type = (ushort)SDL_JoystickType.SDL_JOYSTICK_TYPE_GAMEPAD, naxes = 6, nbuttons = 15, vendor_id = 0x054c, product_id = 0x0ce6,
            nsensors = 2, sensors = sensors, ntouchpads = 1, touchpads = &touch
        };
        var id = SDL_AttachVirtualJoystick(&desc);
        Assert.True(id != 0, SDL_GetError());
        var joystick = SDL_OpenJoystick(id);
        pads.Poll(true);
        Assert.Null(pads.Feel()!.Value.Pose); // Sensoren sind aus, bis sie jemand braucht
        pads.Motion = true;
        SDL_SetJoystickVirtualAxis(joystick, (int)SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHT_TRIGGER, 32767);
        SDL_SetJoystickVirtualTouchpad(joystick, 0, 0, true, 0.25f, 0.75f, 1);
        var up = stackalloc float[] { 0, 9.81f, 0 };
        var turn = stackalloc float[] { 0, 1f, 0 }; // eine Umdrehung in gut sechs Sekunden, links herum
        var watch = System.Diagnostics.Stopwatch.StartNew();
        double begun = 0;
        for (var i = 0; i < 60; i++)
        {
            SDL_SendJoystickVirtualSensorData(joystick, SDL_SensorType.SDL_SENSOR_ACCEL, (ulong)i * 1000, up, 3);
            SDL_SendJoystickVirtualSensorData(joystick, SDL_SensorType.SDL_SENSOR_GYRO, (ulong)i * 1000, turn, 3);
            pads.Poll(true);
            if (i == 1) begun = watch.Elapsed.TotalSeconds;
            Thread.Sleep(5);
        }
        pads.Poll(true);
        var feel = pads.Feel()!.Value;
        Assert.InRange(feel.R, 0.99, 1);
        Assert.Equal((0.25, 0.75), feel.Touch);
        Assert.True(feel is { Adaptive: true, Touchpad: true });
        var yaw = 2 * Math.Atan2(feel.Pose!.Value.Y, feel.Pose.Value.W);
        Assert.InRange(yaw, (watch.Elapsed.TotalSeconds - begun) * 0.8, (watch.Elapsed.TotalSeconds - begun) * 1.2 + 0.02);
        pads.Motion = false;
        pads.Poll(true);
        Assert.Null(pads.Feel()!.Value.Pose);
        SDL_CloseJoystick(joystick);
        SDL_DetachVirtualJoystick(id);
    }

    [Fact]
    public void Lage_bleibt_gerade_und_zeigt_in_die_richtige_Richtung()
    {
        var gravity = new System.Numerics.Vector3(0, 9.81f, 0);
        System.Numerics.Vector3 Rate(float x, float y, float z) => new(x, y, z);
        (double X, double Y) After(System.Numerics.Vector3 rate)
        {
            var motion = new MotionTracker();
            var pose = new RelativePose();
            motion.Update(default, gravity, 0.01f);
            pose.Update(motion.Pose, 0.01);
            for (var i = 0; i < 30; i++)
            {
                motion.Update(rate, System.Numerics.Vector3.Transform(gravity, System.Numerics.Quaternion.Conjugate(motion.Pose)), 0.01f);
                pose.Update(motion.Pose, 0.01);
            }
            return pose.Aim;
        }
        // SDL: positiv heißt gegen den Uhrzeigersinn um die Achse
        Assert.True(After(Rate(0, 0, -1)).X > 0.4); // rechte Seite nach unten
        Assert.True(After(Rate(0, -1, 0)).X > 0.4); // nach rechts gedreht
        Assert.True(After(Rate(-1, 0, 0)).Y < -0.4); // vorne nach unten: Zeiger nach oben
        Assert.True(After(Rate(1, 0, 0)).Y > 0.4);

        // Ein schief messender Sensor kippt die Lage nicht, die Schwerkraft hält dagegen
        var still = new MotionTracker();
        for (var i = 0; i < 6000; i++) still.Update(Rate(0.03f, 0, 0.03f), gravity, 0.01f);
        Assert.True(System.Numerics.Vector3.Transform(System.Numerics.Vector3.UnitY, still.Pose).Y > 0.998);
        // Und falsch herum gestartet findet sie sich sofort
        var tilted = new MotionTracker();
        tilted.Update(default, new(0, -9.81f, 0), 0.01f);
        Assert.True(System.Numerics.Vector3.Transform(-System.Numerics.Vector3.UnitY, tilted.Pose).Y > 0.99);
    }
}
