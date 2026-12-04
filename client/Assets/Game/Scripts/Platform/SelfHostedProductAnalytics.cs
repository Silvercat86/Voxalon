using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>Independent, bounded delivery of product events to our identity service.</summary>
public sealed class SelfHostedProductAnalytics : MonoBehaviour
{
    private const string InstallationKey = "voxalon_analytics_installation_v1";
    private const string QueueKey = "voxalon_analytics_queue_v1";
    private const int MaximumQueuedEvents = 128;
    private const int BatchSize = 16;

    [Serializable]
    private sealed class Event
    {
        public string eventId;
        public string name;
        public string occurredAt;
        public string detail;
        public string launchId;
        public string attemptId;
    }

    [Serializable]
    private sealed class EventQueue { public List<Event> events = new List<Event>(); }

    [Serializable]
    private sealed class EventBatch
    {
        public string installationId;
        public string clientBuild;
        public string platform;
        public string deviceType;
        public string language;
        public Event[] events;
    }

    private readonly EventQueue queue = new EventQueue();
    private string endpoint;
    private string installationId;
    private string launchId;
    private string attemptId;
    private PlatformServices platform;
    private Coroutine delivery;
    private int nextBatchSize = BatchSize;
    private float retryDelaySeconds = 2f;

    public void Configure(string identityBaseUrl, PlatformServices services)
    {
        platform = services;
        endpoint = identityBaseUrl.TrimEnd('/') + "/v1/analytics/events";
        launchId = Guid.NewGuid().ToString("D");
        attemptId = string.Empty;
        queue.events.Clear();
        installationId = ClientCloudPlayerPrefs.GetString(InstallationKey, string.Empty);
        if (!Guid.TryParse(installationId, out _))
        {
            installationId = Guid.NewGuid().ToString("D");
            ClientCloudPlayerPrefs.SetString(InstallationKey, installationId);
            ClientCloudPlayerPrefs.Save();
        }
        try
        {
            EventQueue saved = JsonUtility.FromJson<EventQueue>(ClientCloudPlayerPrefs.GetString(QueueKey, ""));
            if (saved?.events != null)
                queue.events.AddRange(saved.events.GetRange(Math.Max(0, saved.events.Count - MaximumQueuedEvents),
                    Math.Min(saved.events.Count, MaximumQueuedEvents)));
        }
        catch (Exception) { ClientCloudPlayerPrefs.DeleteKey(QueueKey); }
        if (delivery == null) delivery = StartCoroutine(Deliver());
    }

    public void RestoreFromCloud()
    {
        string cloudInstallation = ClientCloudPlayerPrefs.GetString(InstallationKey, string.Empty);
        if (Guid.TryParse(cloudInstallation, out _)) installationId = cloudInstallation;
        try
        {
            EventQueue saved = JsonUtility.FromJson<EventQueue>(
                ClientCloudPlayerPrefs.GetString(QueueKey, ""));
            if (saved?.events == null) return;
            var known = new HashSet<string>();
            var merged = new List<Event>();
            foreach (Event item in saved.events)
                if (item != null && known.Add(item.eventId)) merged.Add(item);
            foreach (Event item in queue.events)
                if (item != null && known.Add(item.eventId)) merged.Add(item);
            queue.events.Clear();
            queue.events.AddRange(merged.GetRange(Math.Max(0, merged.Count - MaximumQueuedEvents),
                Math.Min(merged.Count, MaximumQueuedEvents)));
            Persist();
        }
        catch (Exception exception) { Debug.LogWarning("Cloud analytics queue restore failed: " + exception.Message); }
    }

    public void Record(string name, string detail)
    {
        if (string.IsNullOrWhiteSpace(endpoint) || string.IsNullOrWhiteSpace(name)) return;
        if (queue.events.Count >= MaximumQueuedEvents)
        {
            Debug.LogWarning("Product analytics queue overflow; oldest event was dropped");
            queue.events.RemoveAt(0);
        }
        queue.events.Add(new Event { eventId = Guid.NewGuid().ToString("D"), name = name,
            occurredAt = DateTime.UtcNow.ToString("o"), detail = detail ?? string.Empty,
            launchId = launchId, attemptId = attemptId });
        Persist();
    }

    public void BeginAttempt() => attemptId = Guid.NewGuid().ToString("D");
    public void EnsureAttempt()
    {
        if (string.IsNullOrEmpty(attemptId)) BeginAttempt();
    }
    public string InstallationId => installationId;
    public string LaunchId => launchId;
    public string AttemptId => attemptId;

    private IEnumerator Deliver()
    {
        while (true)
        {
            if (queue.events.Count == 0) { yield return new WaitForSecondsRealtime(2f); continue; }
            var count = Math.Min(nextBatchSize, queue.events.Count);
            var events = queue.events.GetRange(0, count).ToArray();
            var batch = new EventBatch { installationId = installationId,
                clientBuild = ServerCompatibility.ClientVersion,
                platform = platform?.PlatformId ?? "none",
                deviceType = SystemInfo.deviceType.ToString().ToLowerInvariant(),
                language = platform?.Language ?? "en", events = events };
            var payload = Encoding.UTF8.GetBytes(JsonUtility.ToJson(batch));
            using (var request = new UnityWebRequest(endpoint, "POST"))
            {
                request.uploadHandler = new UploadHandlerRaw(payload);
                request.downloadHandler = new DownloadHandlerBuffer();
                request.SetRequestHeader("Content-Type", "application/json");
                request.timeout = 10;
                yield return request.SendWebRequest();
                if (request.result == UnityWebRequest.Result.Success && request.responseCode == 202)
                {
                    RemoveSent(events);
                    nextBatchSize = BatchSize;
                    retryDelaySeconds = 2f;
                    continue;
                }
                // Isolate an invalid event before discarding it; keep other events.
                if (request.responseCode == 400)
                {
                    if (count > 1) nextBatchSize = 1;
                    else { RemoveSent(events); nextBatchSize = BatchSize; }
                    continue;
                }
            }
            yield return new WaitForSecondsRealtime(retryDelaySeconds);
            retryDelaySeconds = Mathf.Min(60f, retryDelaySeconds * 2f);
        }
    }

    private void Persist()
    {
        ClientCloudPlayerPrefs.SetString(QueueKey, JsonUtility.ToJson(queue));
        ClientCloudPlayerPrefs.Save();
    }

    private void RemoveSent(Event[] sent)
    {
        var sentIds = new HashSet<string>();
        foreach (Event item in sent) sentIds.Add(item.eventId);
        queue.events.RemoveAll(item => item != null && sentIds.Contains(item.eventId));
        Persist();
    }
}
