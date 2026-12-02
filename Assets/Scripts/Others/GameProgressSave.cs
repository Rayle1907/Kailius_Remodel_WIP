using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

[Serializable]
public sealed class GameProgressSaveData
{
    public int version = 1;
    public string sceneName;
    public string checkpointPath;
    public float checkpointX;
    public float checkpointY;
}

[Serializable]
public sealed class CollectedPickupProgressData
{
    public int version = 1;
    public List<string> collectedPickupIds = new List<string>();
}

public static class GameProgressSave
{
    public const string SaveKey = "GameProgress.v1";
    private const string CollectedPickupsKey = "CollectedPickups.v1";

    public static bool TryGetSavedScene(out string sceneName)
    {
        GameProgressSaveData data = Read();
        sceneName = data != null ? data.sceneName : string.Empty;
        return data != null && sceneName != "Menu" && Application.CanStreamedLevelBeLoaded(sceneName);
    }

    public static bool TryRestoreCheckpoint(PlayerController player, out Transform checkpoint)
    {
        checkpoint = null;
        if (player == null) return false;

        GameProgressSaveData data = Read();
        if (data == null || data.sceneName != player.gameObject.scene.name) return false;

        checkpoint = ResolveCheckpoint(player.gameObject.scene, data);
        if (checkpoint == null) return false;

        player.transform.position = checkpoint.position;
        Rigidbody2D body = player.GetComponent<Rigidbody2D>();
        if (body != null)
        {
            body.position = checkpoint.position;
            body.linearVelocity = Vector2.zero;
            body.angularVelocity = 0f;
        }
        Physics2D.SyncTransforms();
        return true;
    }

    public static void Save(PlayerController player, Transform checkpoint)
    {
        if (player == null || checkpoint == null) return;
        Scene scene = player.gameObject.scene;
        if (!scene.IsValid() || scene.name == "Menu") return;

        GameProgressSaveData data = new GameProgressSaveData
        {
            sceneName = scene.name,
            checkpointPath = GetHierarchyPath(checkpoint),
            checkpointX = checkpoint.position.x,
            checkpointY = checkpoint.position.y
        };
        PlayerPrefs.SetString(SaveKey, JsonUtility.ToJson(data));
        PlayerPrefs.Save();
    }

    public static void Clear()
    {
        PlayerPrefs.DeleteKey(SaveKey);
        PlayerPrefs.DeleteKey(CollectedPickupsKey);
        PlayerPrefs.Save();
    }

    public static void ClearCheckpoint()
    {
        PlayerPrefs.DeleteKey(SaveKey);
        PlayerPrefs.Save();
    }

    public static bool IsPickupCollected(GameObject pickup, string pickupType)
    {
        if (pickup == null || string.IsNullOrWhiteSpace(pickupType)) return false;
        return ReadCollectedPickups().collectedPickupIds.Contains(GetPickupId(pickup, pickupType));
    }

    public static void RecordPickupCollected(GameObject pickup, string pickupType)
    {
        if (pickup == null || string.IsNullOrWhiteSpace(pickupType)) return;
        CollectedPickupProgressData data = ReadCollectedPickups();
        string pickupId = GetPickupId(pickup, pickupType);
        if (!data.collectedPickupIds.Contains(pickupId))
            data.collectedPickupIds.Add(pickupId);
        PlayerPrefs.SetString(CollectedPickupsKey, JsonUtility.ToJson(data));
        PlayerPrefs.Save();
    }

    private static GameProgressSaveData Read()
    {
        string json = PlayerPrefs.GetString(SaveKey, string.Empty);
        if (string.IsNullOrEmpty(json)) return null;

        try
        {
            GameProgressSaveData data = JsonUtility.FromJson<GameProgressSaveData>(json);
            if (data != null && data.version == 1 && !string.IsNullOrWhiteSpace(data.sceneName)) return data;
        }
        catch (ArgumentException exception)
        {
            Debug.LogError("Game progress could not be loaded. The save was preserved. " + exception.Message);
            return null;
        }

        Debug.LogError("Game progress could not be loaded. The save was preserved.");
        return null;
    }

    private static Transform ResolveCheckpoint(Scene scene, GameProgressSaveData data)
    {
        Transform checkpoint = ResolvePath(scene, data.checkpointPath);
        if (IsCheckpoint(checkpoint) && IsNearSavedPosition(checkpoint, data)) return checkpoint;

        GameObject[] respawns = GameObject.FindGameObjectsWithTag("ReSpawn");
        float bestDistance = 0.5f;
        foreach (GameObject respawn in respawns)
        {
            if (respawn.scene != scene) continue;
            float distance = Vector2.Distance(respawn.transform.position, new Vector2(data.checkpointX, data.checkpointY));
            if (distance >= bestDistance) continue;
            bestDistance = distance;
            checkpoint = respawn.transform;
        }

        return checkpoint;
    }

    private static bool IsCheckpoint(Transform transform)
    {
        return transform != null && transform.CompareTag("ReSpawn");
    }

    private static bool IsNearSavedPosition(Transform checkpoint, GameProgressSaveData data)
    {
        return Vector2.Distance(checkpoint.position, new Vector2(data.checkpointX, data.checkpointY)) <= 0.05f;
    }

    private static string GetHierarchyPath(Transform target)
    {
        List<int> indices = new List<int>();
        Transform root = target;
        while (root.parent != null)
        {
            indices.Add(root.GetSiblingIndex());
            root = root.parent;
        }

        GameObject[] roots = target.gameObject.scene.GetRootGameObjects();
        indices.Add(Array.IndexOf(roots, root.gameObject));
        indices.Reverse();
        return string.Join(".", indices);
    }

    private static Transform ResolvePath(Scene scene, string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        string[] segments = path.Split('.');
        if (!int.TryParse(segments[0], out int rootIndex)) return null;
        GameObject[] roots = scene.GetRootGameObjects();
        if (rootIndex < 0 || rootIndex >= roots.Length) return null;

        Transform current = roots[rootIndex].transform;
        for (int index = 1; index < segments.Length; index++)
        {
            if (!int.TryParse(segments[index], out int childIndex)
                || childIndex < 0 || childIndex >= current.childCount) return null;
            current = current.GetChild(childIndex);
        }
        return current;
    }

    private static CollectedPickupProgressData ReadCollectedPickups()
    {
        string json = PlayerPrefs.GetString(CollectedPickupsKey, string.Empty);
        if (string.IsNullOrEmpty(json)) return new CollectedPickupProgressData();

        try
        {
            CollectedPickupProgressData data = JsonUtility.FromJson<CollectedPickupProgressData>(json);
            if (data != null && data.version == 1 && data.collectedPickupIds != null) return data;
        }
        catch (ArgumentException exception)
        {
            Debug.LogError("Collected pickup progress could not be loaded. The save was preserved. " + exception.Message);
            return new CollectedPickupProgressData();
        }

        Debug.LogError("Collected pickup progress could not be loaded. The save was preserved.");
        return new CollectedPickupProgressData();
    }

    private static string GetPickupId(GameObject pickup, string pickupType)
    {
        Scene scene = pickup.scene;
        string sceneId = string.IsNullOrWhiteSpace(scene.path) ? scene.name : scene.path;
        return sceneId + ":" + pickupType + ":" + GetHierarchyPath(pickup.transform);
    }
}
