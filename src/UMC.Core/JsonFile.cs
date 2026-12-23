// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Text.Json;
using System.Text.Json.Serialization;

namespace UMC.Core;

/// <summary>Одно значение в файле JSON. Сбой при записи не портит прежний файл.</summary>
public sealed class JsonFile<T>(string path) where T : class, new()
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Сохранённое значение; новое, если файла нет или он испорчен.</summary>
    public T Load()
    {
        try
        {
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options) ?? new T();
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return new T();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Файл занят или закрыт для чтения: программа всё равно должна открыться.
            return new T();
        }
        catch (JsonException)
        {
            // Испорченный файл откладываем в сторону, чтобы следующее сохранение его не затёрло.
            File.Move(path, path + ".bad", overwrite: true);
            return new T();
        }
    }

    public void Save(T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(value, Options));
        File.Move(temporary, path, overwrite: true);
    }
}
