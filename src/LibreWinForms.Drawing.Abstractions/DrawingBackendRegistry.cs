// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics.CodeAnalysis;

namespace LibreWinForms.Drawing.Abstractions;

/// <summary>
/// Thread-safe registry for pluggable 2D drawing backends (such as FerroUI and ProGPU).
/// </summary>
public static class LibreDrawingBackendRegistry
{
    private static readonly Lock s_lock = new();
    private static readonly Dictionary<string, Entry> s_entries = new(StringComparer.OrdinalIgnoreCase);
    private static string? s_defaultName;

    public static void Register(string name, Func<ILibreDrawingBackend> factory, bool setAsDefault = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(factory);

        lock (s_lock)
        {
            s_entries[name] = new Entry(factory, instance: null);
            if (setAsDefault || s_defaultName is null)
            {
                s_defaultName = name;
            }
        }
    }

    public static void RegisterInstance(ILibreDrawingBackend backend, bool setAsDefault = false)
    {
        ArgumentNullException.ThrowIfNull(backend);
        ArgumentException.ThrowIfNullOrWhiteSpace(backend.Name);

        lock (s_lock)
        {
            s_entries[backend.Name] = new Entry(factory: null, backend);
            if (setAsDefault || s_defaultName is null)
            {
                s_defaultName = backend.Name;
            }
        }
    }

    public static bool Unregister(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        lock (s_lock)
        {
            bool removed = s_entries.Remove(name);
            if (removed && string.Equals(s_defaultName, name, StringComparison.OrdinalIgnoreCase))
            {
                s_defaultName = s_entries.Count > 0 ? s_entries.Keys.First() : null;
            }

            return removed;
        }
    }

    public static void SetDefault(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        lock (s_lock)
        {
            if (!s_entries.ContainsKey(name))
            {
                throw new KeyNotFoundException($"Drawing backend '{name}' is not registered.");
            }

            s_defaultName = name;
        }
    }

    public static string? DefaultBackendName
    {
        get
        {
            lock (s_lock)
            {
                return s_defaultName;
            }
        }
    }

    public static IReadOnlyList<string> GetRegisteredNames()
    {
        lock (s_lock)
        {
            return [.. s_entries.Keys];
        }
    }

    public static bool TryGet(string name, [NotNullWhen(true)] out ILibreDrawingBackend? backend)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            backend = null;
            return false;
        }

        Entry entry;
        lock (s_lock)
        {
            if (!s_entries.TryGetValue(name, out entry!))
            {
                backend = null;
                return false;
            }
        }

        backend = entry.GetOrCreate();
        return true;
    }

    public static bool TryGetDefault([NotNullWhen(true)] out ILibreDrawingBackend? backend)
    {
        string? name;
        lock (s_lock)
        {
            name = s_defaultName;
        }

        if (name is null)
        {
            backend = null;
            return false;
        }

        return TryGet(name, out backend);
    }

    public static ILibreDrawingBackend GetDefault()
        => TryGetDefault(out ILibreDrawingBackend? backend)
            ? backend
            : throw new InvalidOperationException("No LibreWinForms drawing backend is registered.");

    public static void Clear()
    {
        lock (s_lock)
        {
            s_entries.Clear();
            s_defaultName = null;
        }
    }

    private sealed class Entry(Func<ILibreDrawingBackend>? factory, ILibreDrawingBackend? instance)
    {
        private readonly Lock _entryLock = new();
        private ILibreDrawingBackend? _instance = instance;

        internal ILibreDrawingBackend GetOrCreate()
        {
            ILibreDrawingBackend? current = Volatile.Read(ref _instance);
            if (current is not null)
            {
                return current;
            }

            lock (_entryLock)
            {
                if (_instance is null)
                {
                    _instance = factory!() ?? throw new InvalidOperationException("Drawing backend factory returned null.");
                }

                return _instance;
            }
        }
    }
}
