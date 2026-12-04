using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;

[InitializeOnLoad]
public static class CodexTestBridge
{
    private const string RequestRelativePath = "Temp/CodexTestRequest.json";
    private const string ResultRelativePath = "Logs/CodexTestResult.json";
    private const string RefreshStampRelativePath = "Temp/CodexTestRefreshStamp.txt";
    private const string RunningSessionKey = "MineOnline.CodexTestBridge.Running";
    private static double nextPollTime;
    private static TestRunnerApi runner;
    private static ResultCallbacks callbacks;

    [Serializable]
    private sealed class TestRequest
    {
        public string id;
        public string mode;
    }

    [Serializable]
    private sealed class TestRunResult
    {
        public string requestId;
        public string mode;
        public string status;
        public int passed;
        public int failed;
        public int skipped;
        public int inconclusive;
        public double durationSeconds;
        public string finishedAtUtc;
        public List<TestFailure> failures = new List<TestFailure>();
    }

    [Serializable]
    private sealed class TestFailure
    {
        public string name;
        public string message;
        public string stackTrace;
    }

    private sealed class ResultCallbacks : IErrorCallbacks
    {
        private readonly TestRequest request;
        private readonly List<TestFailure> failures = new List<TestFailure>();

        public ResultCallbacks(TestRequest request)
        {
            this.request = request;
        }

        public void RunStarted(ITestAdaptor testsToRun)
        {
            WriteResult(new TestRunResult
            {
                requestId = request.id,
                mode = request.mode,
                status = "running"
            });
        }

        public void RunFinished(ITestResultAdaptor result)
        {
            WriteResult(new TestRunResult
            {
                requestId = request.id,
                mode = request.mode,
                status = result.FailCount == 0 ? "passed" : "failed",
                passed = result.PassCount,
                failed = result.FailCount,
                skipped = result.SkipCount,
                inconclusive = result.InconclusiveCount,
                durationSeconds = result.Duration,
                finishedAtUtc = DateTime.UtcNow.ToString("O"),
                failures = failures
            });
            SessionState.EraseBool(RunningSessionKey);
            CleanupRunner();
            Debug.Log($"Codex test run {request.id} finished: {result.PassCount} passed, {result.FailCount} failed");
        }

        public void TestStarted(ITestAdaptor test) { }

        public void TestFinished(ITestResultAdaptor result)
        {
            if (result.HasChildren || result.FailCount == 0)
                return;
            failures.Add(new TestFailure
            {
                name = result.FullName,
                message = result.Message,
                stackTrace = result.StackTrace
            });
        }

        public void OnError(string message)
        {
            WriteResult(new TestRunResult
            {
                requestId = request.id,
                mode = request.mode,
                status = "bridge_error",
                failed = 1,
                finishedAtUtc = DateTime.UtcNow.ToString("O"),
                failures = new List<TestFailure>
                {
                    new TestFailure { name = "Unity Test Runner", message = message }
                }
            });
            SessionState.EraseBool(RunningSessionKey);
            CleanupRunner();
        }
    }

    static CodexTestBridge()
    {
        SessionState.EraseBool(RunningSessionKey);
        EditorApplication.update += Poll;
    }

    [MenuItem("Tools/Voxalon/Tests/Run EditMode Tests")]
    private static void RunEditModeFromMenu()
    {
        QueueRequest("EditMode");
    }

    [MenuItem("Tools/Voxalon/Tests/Run PlayMode Tests")]
    private static void RunPlayModeFromMenu()
    {
        QueueRequest("PlayMode");
    }

    private static void QueueRequest(string mode)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(RequestPath));
        File.WriteAllText(RequestPath, JsonUtility.ToJson(new TestRequest
        {
            id = Guid.NewGuid().ToString("N"),
            mode = mode
        }, true));
        Poll(force: true);
    }

    private static void Poll()
    {
        Poll(force: false);
    }

    private static void Poll(bool force)
    {
        if (!force && EditorApplication.timeSinceStartup < nextPollTime)
            return;
        nextPollTime = EditorApplication.timeSinceStartup + 0.5;

        if (EditorApplication.isCompiling || EditorApplication.isUpdating ||
            EditorApplication.isPlayingOrWillChangePlaymode || SessionState.GetBool(RunningSessionKey, false) ||
            !File.Exists(RequestPath))
            return;

        TestRequest request;
        try
        {
            request = JsonUtility.FromJson<TestRequest>(File.ReadAllText(RequestPath));
            if (request == null || string.IsNullOrWhiteSpace(request.id))
                throw new InvalidDataException("Test request has no id");
            if (request.mode != "EditMode" && request.mode != "PlayMode")
                throw new InvalidDataException($"Unsupported test mode: {request.mode}");
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            File.Delete(RequestPath);
            return;
        }

        if (!File.Exists(RefreshStampPath) || File.ReadAllText(RefreshStampPath) != request.id)
        {
            File.WriteAllText(RefreshStampPath, request.id);
            AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);
            return;
        }

        File.Delete(RequestPath);
        File.Delete(RefreshStampPath);
        SessionState.SetBool(RunningSessionKey, true);
        callbacks = new ResultCallbacks(request);
        runner = ScriptableObject.CreateInstance<TestRunnerApi>();
        runner.RegisterCallbacks(callbacks);
        var filter = new Filter
        {
            testMode = request.mode == "PlayMode" ? TestMode.PlayMode : TestMode.EditMode
        };

        try
        {
            runner.Execute(new ExecutionSettings(filter));
        }
        catch (Exception exception)
        {
            SessionState.EraseBool(RunningSessionKey);
            WriteResult(new TestRunResult
            {
                requestId = request.id,
                mode = request.mode,
                status = "bridge_error",
                failed = 1,
                finishedAtUtc = DateTime.UtcNow.ToString("O"),
                failures = new List<TestFailure>
                {
                    new TestFailure { name = "CodexTestBridge", message = exception.Message, stackTrace = exception.ToString() }
                }
            });
            CleanupRunner();
            Debug.LogException(exception);
        }
    }

    private static void CleanupRunner()
    {
        if (runner != null && callbacks != null)
            runner.UnregisterCallbacks(callbacks);
        if (runner != null)
            UnityEngine.Object.DestroyImmediate(runner);
        runner = null;
        callbacks = null;
    }

    private static void WriteResult(TestRunResult result)
    {
        string path = ResultPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonUtility.ToJson(result, true));
        if (File.Exists(path)) File.Delete(path);
        File.Move(temporary, path);
    }

    private static string RequestPath => Path.GetFullPath(Path.Combine(Application.dataPath, "..", RequestRelativePath));
    private static string ResultPath => Path.GetFullPath(Path.Combine(Application.dataPath, "..", ResultRelativePath));
    private static string RefreshStampPath => Path.GetFullPath(Path.Combine(Application.dataPath, "..", RefreshStampRelativePath));
}
