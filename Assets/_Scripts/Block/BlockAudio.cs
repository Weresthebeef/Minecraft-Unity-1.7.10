using System.Collections.Generic;
using UnityEngine;

internal static class BlockAudio
{
    internal enum Action
    {
        Break,
        Place,
        Step
    }

    private enum Surface
    {
        Soil,
        Grass,
        Sand,
        Stone,
        Wood,
        Leaves,
        Glass
    }

    private const int SampleRate = 24000;
    private static readonly Dictionary<(Action, Surface), AudioClip[]> Banks = new();

    public static void Play(Action action, BlockType block, Vector3 position)
    {
        if (block == BlockType.Air || block == BlockType.Nothing || block == BlockType.Water) return;

        var surface = block switch
        {
            BlockType.Dirt => Surface.Soil,
            BlockType.Grass => Surface.Grass,
            BlockType.Sand => Surface.Sand,
            BlockType.Log or BlockType.WoodenSlab => Surface.Wood,
            BlockType.Leaves => Surface.Leaves,
            BlockType.Glass => Surface.Glass,
            _ => Surface.Stone
        };
        var key = (action, surface);
        if (!Banks.TryGetValue(key, out var clips))
        {
            var folder = $"Sounds/Blocks/{action}/{surface}";
            clips = Resources.LoadAll<AudioClip>(folder);
            if (clips.Length == 0)
            {
                clips = new AudioClip[3];
                for (var variant = 0; variant < clips.Length; variant++)
                {
                    clips[variant] = CreatePlaceholder(action, surface, variant);
                }
            }
            Banks.Add(key, clips);
        }

        var volume = action switch
        {
            Action.Break => 0.65f,
            Action.Place => 0.55f,
            _ => 0.35f
        };
        AudioSource.PlayClipAtPoint(clips[Random.Range(0, clips.Length)], position, volume);
    }

    private static AudioClip CreatePlaceholder(Action action, Surface surface, int variant)
    {
        var random = new System.Random(3419 + (int)action * 211 + (int)surface * 19 + variant);
        var duration = action == Action.Break ? 0.19f : action == Action.Place ? 0.095f : 0.12f;
        var frequency = surface switch
        {
            Surface.Wood => 210f,
            Surface.Stone => 430f,
            Surface.Glass => 1120f,
            Surface.Sand => 135f,
            _ => 165f
        };
        var toneWeight = surface is Surface.Wood or Surface.Stone or Surface.Glass ? 0.4f : 0.1f;
        frequency *= 0.93f + variant * 0.07f;
        var samples = new float[Mathf.RoundToInt(duration * SampleRate)];
        var lowNoise = 0f;
        for (var index = 0; index < samples.Length; index++)
        {
            var time = index / (float)SampleRate;
            var noise = (float)(random.NextDouble() * 2.0 - 1.0);
            lowNoise = Mathf.Lerp(lowNoise, noise, surface is Surface.Stone or Surface.Glass ? 0.48f : 0.15f);
            var tone = Mathf.Sin(2 * Mathf.PI * frequency * time);
            var envelope = Mathf.Min(time * 500f, 1f) * Mathf.Pow(1f - time / duration, 3f);
            if (action == Action.Break)
            {
                var crack = (time - 0.032f) * 35f;
                if (crack >= 0f) envelope += 0.23f * Mathf.Exp(-crack * 4f);
            }
            samples[index] = (lowNoise * (1f - toneWeight) + tone * toneWeight) * envelope * 0.75f;
        }

        var clip = AudioClip.Create($"{action} {surface} placeholder {variant + 1}",
            samples.Length, 1, SampleRate, false);
        clip.SetData(samples, 0);
        return clip;
    }
}
