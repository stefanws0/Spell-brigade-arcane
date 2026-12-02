namespace SpellBrigadeArcane.Game;

using TMPro;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>A floating text in the world (TextMeshPro) that always faces the camera. This PC only.</summary>
internal sealed class WorldLabel
{
    private readonly GameObject _root;
    private readonly TextMeshPro _text;

    private WorldLabel(GameObject root, TextMeshPro text)
    {
        _root = root;
        _text = text;
    }

    public static WorldLabel? Create(string name, Color color)
    {
        try
        {
            var root = new GameObject(name);
            var text = root.AddComponent<TextMeshPro>();
            // a TextMeshPro made from code has no font in this game: borrow the game's own
            var sample = Object.FindObjectOfType<TMP_Text>();
            if (sample != null && sample.font != null)
            {
                text.font = sample.font;
                ModLog.InfoOnce("world-label-font", $"WorldLabel: using the game's font '{sample.font.name}'.");
            }
            else
            {
                ModLog.WarnOnce("world-label-nofont", "WorldLabel: no game font found; floating text may be invisible.");
            }

            text.alignment = TextAlignmentOptions.Center;
            text.fontSize = 10f;
            text.color = color;
            text.outlineWidth = 0.2f;
            text.outlineColor = new Color32(0, 0, 0, 255);
            text.enableWordWrapping = false;
            return new WorldLabel(root, text);
        }
        catch (System.Exception ex)
        {
            ModLog.WarnOnce("world-label", $"WorldLabel: can't make floating text ({ex.Message}); labels are off.");
            return null;
        }
    }

    public void Show(Vector3 position, string text)
    {
        if (_root == null) return;
        _root.transform.position = position;
        if (_text.text != text) _text.text = text;
        var camera = Camera.main;
        if (camera != null) _root.transform.rotation = Quaternion.LookRotation(_root.transform.position - camera.transform.position, camera.transform.up);
    }

    public void Destroy()
    {
        if (_root != null) Object.Destroy(_root);
    }
}
