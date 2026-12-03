using Godot;
using System;
using System.Collections.Generic;
public partial class Sample : Node
{
  public static float VolumeDb { get; set; } = 0;
  private static Sample Instance;

  // One persistent player per sound, using polyphony instead of creating/freeing a node for every hit.
  private static readonly Dictionary<(string, float), AudioStreamPlayer> Players = new();
  private static readonly List<(string, float)> Pending = new();
  /// <summary>Paths that failed to load (or are deliberately empty skin sounds): not retried on every hit.</summary>
  private static readonly HashSet<string> Missing = new();
  private const int Polyphony = 16;

  public override void _Ready()
  {
    ProcessMode = ProcessModeEnum.Always;
    Instance = this;
    foreach (var (path, pitch) in Pending) Play(path, pitch);
    Pending.Clear();
  }

  public static void PlaySample(string path, float audiopitch = 1)
  {
    if (string.IsNullOrEmpty(path)) return;
    // Pitch 0 or below is an engine error (the results score tick starts at 0% accuracy), and every distinct pitch
    // gets its own cached player, so round it: a tick rising in tiny steps made hundreds of players.
    if (float.IsNaN(audiopitch)) audiopitch = 1;
    audiopitch = MathF.Round(Math.Clamp(audiopitch, 0.05f, 4f) * 50f) / 50f;
    if (Instance == null || !Instance.IsInsideTree())
    {
      Pending.Add((path, audiopitch));
      return;
    }
    Play(path, audiopitch);
  }

  /// <summary>A sound file outside the project (osu! skin sounds), decoded at runtime; null if it can't be read.</summary>
  private static AudioStream LoadFromDisk(string path)
  {
    try
    {
      if (!System.IO.File.Exists(path)) return null;
      var bytes = System.IO.File.ReadAllBytes(path);
      if (bytes.Length == 0) return null; // osu! skins mute a sound with an empty file
      // Skins often name files by the wrong extension, so sniff the header.
      if (bytes.Length > 4 && bytes[0] == 'O' && bytes[1] == 'g' && bytes[2] == 'g' && bytes[3] == 'S')
        return AudioStreamOggVorbis.LoadFromBuffer(bytes);
      if (bytes.Length > 12 && bytes[0] == 'R' && bytes[1] == 'I' && bytes[2] == 'F' && bytes[3] == 'F')
        return AudioStreamWav.LoadFromBuffer(bytes);
      return new AudioStreamMP3 { Data = bytes };
    }
    catch (Exception e)
    {
      GD.PrintErr($"[Sample] can't load {path}: {e.Message}");
      return null;
    }
  }

  private static void Play(string path, float audiopitch)
  {
    if (!Players.TryGetValue((path, audiopitch), out var player) || !IsInstanceValid(player))
    {
      if (Missing.Contains(path)) return;
      var audioStream = path.StartsWith("res://") ? ResourceLoader.Load<AudioStream>(path) : LoadFromDisk(path);
      if (audioStream == null)
      {
        GD.PrintErr("Failed to load audio stream from path: " + path);
        Missing.Add(path);
        return;
      }
      player = new AudioStreamPlayer
      {
        Bus = "Effects",
        Stream = audioStream,
        PitchScale = audiopitch,
        MaxPolyphony = Polyphony,
        ProcessMode = ProcessModeEnum.Always,
      };
      Instance.AddChild(player);
      Players[(path, audiopitch)] = player;
    }

    float db = VolumeDb;
    if (float.IsNaN(db)) db = 0;
    player.VolumeDb = db;
    player.Play();
  }
}
