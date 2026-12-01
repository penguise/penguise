using UnityEngine;

// Plays sprite frames on one SpriteRenderer, over and over with a pause after the last frame, until Stop
// (hidden while stopped), or once and then hides. Used for igloo cues drawn as frames, e.g. the shield preview. Also plays in Edit
// mode.
[ExecuteAlways]
public sealed class SpriteFlipbook : MonoBehaviour
{
    [SerializeField, HideInInspector] private SpriteRenderer target;
    private Sprite[] frames;
    private float fps, hold, time;
    private bool once;
    private double lastTick;

    public bool Playing => frames != null;

    public void Setup(SpriteRenderer renderer)
    {
        target = renderer;
        target.enabled = false;
    }

    // `playOnce`: plays the frames one time, then hides (no pause, no repeat).
    public void Play(Sprite[] sprites, float framesPerSecond, float pause, bool playOnce = false)
    {
        once = playOnce;
        if (target == null || sprites == null || sprites.Length == 0 || framesPerSecond <= 0f)
            return;
        frames = sprites;
        fps = framesPerSecond;
        hold = Mathf.Max(0f, pause);
        time = 0f;
        lastTick = Now;
        target.enabled = true;
        Show();
#if UNITY_EDITOR
        SetEditorTicking(!Application.isPlaying);
#endif
    }

    public void Stop()
    {
        frames = null;
        if (target != null)
            target.enabled = false;
    }

    private void Show()
    {
        if (once && time >= frames.Length / fps)
        {
            Stop();
            return;
        }
        float t = Mathf.Repeat(time, frames.Length / fps + hold);
        target.sprite = frames[Mathf.Min(frames.Length - 1, Mathf.FloorToInt(t * fps + 1e-4f))];
    }

    private void Tick(float seconds)
    {
        if (frames == null || target == null)
            return;
        time += seconds;
        Show();
    }

    private void Update()
    {
        if (Application.isPlaying)
            Tick(Time.deltaTime);
    }

    private static double Now =>
#if UNITY_EDITOR
        UnityEditor.EditorApplication.timeSinceStartup;
#else
        Time.realtimeSinceStartupAsDouble;
#endif

#if UNITY_EDITOR
    private bool editorTicking;

    private void SetEditorTicking(bool on)
    {
        if (on == editorTicking)
            return;
        editorTicking = on;
        if (on)
            UnityEditor.EditorApplication.update += EditorTick;
        else
            UnityEditor.EditorApplication.update -= EditorTick;
    }

    private void EditorTick()
    {
        if (this == null || Application.isPlaying || frames == null)
        {
            SetEditorTicking(false);
            return;
        }
        double now = Now;
        Tick(Mathf.Min((float)(now - lastTick), 0.1f));
        lastTick = now;
        UnityEditor.EditorApplication.QueuePlayerLoopUpdate();
        UnityEditor.SceneView.RepaintAll();
    }

    private void OnDisable() => SetEditorTicking(false);
#endif
}
