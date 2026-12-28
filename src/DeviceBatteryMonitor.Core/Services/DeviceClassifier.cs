using DeviceBatteryMonitor.Core.Models;

namespace DeviceBatteryMonitor.Core.Services;

/// <summary>
/// Определяет тип устройства (мышь, клавиатура, наушники, геймпад и т.д.) по подсказкам API,
/// Bluetooth Class of Device и ключевым словам в названии.
/// </summary>
public static class DeviceClassifier
{
    public static DeviceCategory Classify(
        string name,
        DeviceCategory hint = DeviceCategory.Unknown,
        uint? classOfDevice = null)
    {
        if (hint is not DeviceCategory.Unknown and not DeviceCategory.Other)
            return hint;

        var fromCod = ClassifyFromClassOfDevice(classOfDevice);
        if (fromCod != DeviceCategory.Unknown)
            return fromCod;

        var fromName = ClassifyFromName(name);
        if (fromName != DeviceCategory.Unknown)
            return fromName;

        return hint == DeviceCategory.Other ? DeviceCategory.Other : DeviceCategory.Other;
    }

    public static DeviceCategory ClassifyFromClassOfDevice(uint? cod)
    {
        if (!cod.HasValue || cod.Value == 0)
            return DeviceCategory.Unknown;

        // Bluetooth Class of Device: Major Device Class = биты 12..8, Minor = биты 7..2
        uint major = (cod.Value >> 8) & 0x1F;
        uint minor = (cod.Value >> 2) & 0x3F;

        switch (major)
        {
            case 0x05: // Peripheral
            {
                uint top = (minor >> 4) & 0x03;
                uint low = minor & 0x0F;
                if (top == 0x01) return DeviceCategory.Keyboard;
                if (top == 0x02) return DeviceCategory.Mouse;
                if (top == 0x03) return DeviceCategory.Keyboard; // Combo keyboard + pointing
                if (low is 0x01 or 0x02) return DeviceCategory.Gamepad; // Joystick / Gamepad
                break;
            }
            case 0x04: // Audio/Video
            {
                return minor switch
                {
                    0x01 or 0x02 or 0x06 => DeviceCategory.Headphones, // Wearable headset, Hands-free, Headphones
                    0x04 or 0x05 or 0x08 or 0x0A => DeviceCategory.Speaker, // Microphone / Loudspeaker / Portable / HiFi
                    _ => DeviceCategory.Headphones
                };
            }
        }

        return DeviceCategory.Unknown;
    }

    public static DeviceCategory ClassifyFromName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return DeviceCategory.Unknown;

        string n = name.ToLowerInvariant();

        // Геймпады / контроллеры
        if (ContainsAny(n, "xbox", "dualsense", "dualshock", "playstation", "gamepad", "controller",
                "joystick", "joy-con", "pro controller", "8bitdo", "gamesir", "flydigi", "геймпад", "контроллер", "джойстик"))
            return DeviceCategory.Gamepad;

        // Внутриканальные наушники (TWS)
        if (ContainsAny(n, "airpods", "buds", "earbuds", "earpods", "freebuds", "soundcore life p",
                "galaxy buds", "pixel buds", "beats studio buds", "tws", "wf-1000", "wf-c"))
            return DeviceCategory.Earbuds;

        // Наушники / гарнитуры
        if (ContainsAny(n, "headphone", "headset", "wh-1000", "wh-ch", "beats", "arctis", "cloud",
                "kraken", "blackshark", "barracuda", "hyperx", "jabra", "bose", "sennheiser", "qc35", "qc45",
                "momentum", "marshall", "edifier", "anker", "soundcore", "sony", "jbl", "g733", "g pro x", "g435",
                "наушник", "гарнитур"))
            return DeviceCategory.Headphones;

        // Колонки
        if (ContainsAny(n, "speaker", "boombox", "charge ", "flip ", "xtreme", "soundlink", "sonos",
                "yandex station", "колонка", "динамик"))
            return DeviceCategory.Speaker;

        // Клавиатуры
        if (ContainsAny(n, "keyboard", "keychron", "mx keys", "k380", "k480", "k580", "k780", "k860",
                "craft", "apex pro", "blackwidow", "deathstalker", "huntsman", "numpad", "magic keyboard",
                "клавиатур"))
            return DeviceCategory.Keyboard;

        // Мыши
        if (ContainsAny(n, "mouse", "mx master", "mx anywhere", "mx vertical", "mx ergo", "lift",
                "g305", "g502", "g604", "g703", "g903", "superlight", "deathadder", "viper", "basilisk",
                "orochi", "aerox", "rival", "pulsefire", "model o", "magic mouse", "trackball", "мышь", "мышк"))
            return DeviceCategory.Mouse;

        // Стилусы
        if (ContainsAny(n, "pencil", "stylus", "surface pen", "slim pen", "стилус"))
            return DeviceCategory.Stylus;

        return DeviceCategory.Unknown;
    }

    private static bool ContainsAny(string text, params string[] keywords)
    {
        foreach (var kw in keywords)
        {
            if (text.Contains(kw, StringComparison.Ordinal))
                return true;
        }
        return false;
    }
}
