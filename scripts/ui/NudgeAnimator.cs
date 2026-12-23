using Godot;

namespace ClaudeLiveMessenger.UI;

/// <summary>
/// El clásico "Zumbido": sacude suavemente el contenido de la ventana, toca un sonido sintetizado
/// (sin archivos de audio) y pide atención al sistema si la ventana no tiene el foco.
/// Se sacude el contenido y no la ventana del sistema operativo para que funcione igual en Windows, X11 y Wayland.
/// </summary>
public partial class NudgeAnimator : Node
{
    private const int MixRate = 22050;

    private AudioStreamPlayer? _player;
    private Tween? _tween;
    private Vector2I? _windowOrigin;
    private Window? _shaking;

    public bool PlaySound { get; set; } = true;

    public override void _Ready()
    {
        _player = new AudioStreamPlayer { Stream = BuildChime(), VolumeDb = -6f };
        AddChild(_player);
    }

    /// <summary>
    /// Sacude la ventana de conversación entera, como el Zumbido original. Si la ventana está incrustada, oculta o el
    /// sistema no deja moverla (Wayland), sacude su contenido.
    /// </summary>
    public void Nudge(Window window, Control content)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(content);
        bool movable = window.Visible && !window.IsEmbedded() && window.Mode == Window.ModeEnum.Windowed
            && !DisplayServer.GetName().Equals("wayland", StringComparison.OrdinalIgnoreCase);
        if (!movable)
        {
            Nudge(content);
            return;
        }

        _tween?.Kill();
        if (_windowOrigin is Vector2I pending && _shaking == window)
        {
            window.Position = pending; // un Zumbido anterior quedó a medias: se parte de la posición real
        }

        Vector2I origin = window.Position;
        _windowOrigin = origin;
        _shaking = window;
        _tween = window.CreateTween();
        int[] offsets = [10, -9, 7, -6, 4, -3, 2, 0];
        for (int i = 0; i < offsets.Length; i++)
        {
            int y = offsets[i] == 0 ? 0 : (i % 2 == 0 ? 2 : -2);
            _tween.TweenProperty(window, "position", origin + new Vector2I(offsets[i], y), 0.035f);
        }

        _tween.TweenCallback(Callable.From(() => { _windowOrigin = null; }));
        if (PlaySound)
        {
            _player?.Play();
        }

        if (!window.HasFocus())
        {
            window.RequestAttention();
        }
    }

    public void Nudge(Control target)
    {
        ArgumentNullException.ThrowIfNull(target);

        _tween?.Kill();
        Vector2 origin = Vector2.Zero;
        target.Position = origin;
        _tween = target.CreateTween();
        float[] offsets = [10f, -9f, 7f, -6f, 4f, -3f, 2f, 0f];
        for (int i = 0; i < offsets.Length; i++)
        {
            float y = i % 2 == 0 ? 2f : -2f;
            _tween.TweenProperty(target, "position", origin + new Vector2(offsets[i], offsets[i] == 0f ? 0f : y), 0.035f)
                  .SetTrans(Tween.TransitionType.Sine);
        }

        if (PlaySound)
        {
            _player?.Play();
        }

        if (!target.GetWindow().HasFocus())
        {
            DisplayServer.WindowRequestAttention();
        }
    }

    /// <summary>Dos tonos cortos (ding-dong) generados como PCM de 16 bits.</summary>
    private static AudioStreamWav BuildChime()
    {
        (float Frequency, float Seconds)[] notes = [(880f, 0.12f), (660f, 0.18f)];
        int total = 0;
        foreach ((float _, float seconds) in notes)
        {
            total += (int)(seconds * MixRate);
        }

        byte[] data = new byte[total * 2];
        int offset = 0;
        foreach ((float frequency, float seconds) in notes)
        {
            int samples = (int)(seconds * MixRate);
            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)MixRate;
                float envelope = Mathf.Exp(-6f * t / seconds) * Mathf.Min(1f, i / 200f);
                float value = (Mathf.Sin(Mathf.Tau * frequency * t) + (0.3f * Mathf.Sin(Mathf.Tau * frequency * 2f * t))) * 0.35f * envelope;
                short sample = (short)Mathf.Clamp(value * short.MaxValue, short.MinValue, short.MaxValue);
                data[offset++] = (byte)(sample & 0xFF);
                data[offset++] = (byte)((sample >> 8) & 0xFF);
            }
        }

        return new AudioStreamWav
        {
            Format = AudioStreamWav.FormatEnum.Format16Bits,
            MixRate = MixRate,
            Stereo = false,
            Data = data,
        };
    }
}
