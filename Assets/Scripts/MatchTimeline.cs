using UnityEngine;

// Match clock with the agreed timers (local only: every player runs it from Game's load; host sync
// comes with the match logic). Get ready first (the first day: everyone stands on their slot and
// sees their role, no vote), then night and day in turn with a short pause between them (dusk,
// dawn). Night: choose a target, then use the role. Day: chat and vote in one window.
// GameLayout.TimeOfDay follows the clock: every segment sweeps its own span of hours, so the light
// moves continuously through the whole match. Penguins run into their igloos when night falls and
// back out to their slots when morning comes. Play mode only.
public sealed class MatchTimeline : MonoBehaviour
{
    public enum Step { GetReady, NightFalls, ChooseTarget, UseRole, MorningComes, TalkAndVote }

    [SerializeField, Min(1f)] private float getReadySeconds = 15f;
    [SerializeField, Min(1f)] private float chooseTargetSeconds = 30f;
    [SerializeField, Min(1f)] private float useRoleSeconds = 15f;
    [SerializeField, Min(1f)] private float daySeconds = 180f;
    [SerializeField, Min(0.5f)] private float pauseSeconds = 3f;

    // Hours each segment sweeps (24-hour clock; DayNightCycle: ~19.5 sunset, 21-4.5 night).
    private const float GetReadyFrom = 10f, GetReadyTo = 16f;
    private const float DuskTo = 21f;
    private const float NightTo = 28f; // 4:00 next morning
    private const float DawnTo = 32f;  // 8:00
    private const float DayTo = 40f;   // 16:00

    private GameLayout layout;
    private float started = -1f;
    private bool wasNight;

    public Step CurrentStep { get; private set; } = Step.GetReady;
    // Night/day number, from 1; 0 while getting ready.
    public int Round { get; private set; }
    public float StepSeconds { get; private set; } = 1f;
    public float SecondsLeft { get; private set; } = 1f;
    public bool Running => started >= 0f;

    public static bool IsNight(Step step) => step == Step.NightFalls || step == Step.ChooseTarget || step == Step.UseRole;

    private void Start()
    {
        layout = FindFirstObjectByType<GameLayout>();
        Restart();
    }

    [ContextMenu("Restart")]
    public void Restart()
    {
        if (!Application.isPlaying)
            return;
        started = Time.time;
        wasNight = false;
        // The match owns the penguins: everyone gathers on their slot around the ice.
        if (layout != null)
            layout.EndRunPreview();
        Tick();
    }

    private void Update()
    {
        if (Running)
            Tick();
    }

    private void Tick()
    {
        float t = Time.time - started;
        float hour;
        if (t < getReadySeconds)
        {
            Set(Step.GetReady, 0, getReadySeconds, t);
            hour = Mathf.Lerp(GetReadyFrom, GetReadyTo, t / getReadySeconds);
        }
        else
        {
            t -= getReadySeconds;
            float night = chooseTargetSeconds + useRoleSeconds;
            float cycle = pauseSeconds + night + pauseSeconds + daySeconds;
            int round = Mathf.FloorToInt(t / cycle) + 1;
            t = Mathf.Repeat(t, cycle);
            // The first dusk starts from where getting ready ended; later ones from the end of the day.
            float duskFrom = round == 1 ? GetReadyTo : DayTo - 24f;
            if (t < pauseSeconds)
            {
                Set(Step.NightFalls, round, pauseSeconds, t);
                hour = Mathf.Lerp(duskFrom, DuskTo, t / pauseSeconds);
            }
            else if ((t -= pauseSeconds) < night)
            {
                if (t < chooseTargetSeconds)
                    Set(Step.ChooseTarget, round, chooseTargetSeconds, t);
                else
                    Set(Step.UseRole, round, useRoleSeconds, t - chooseTargetSeconds);
                hour = Mathf.Lerp(DuskTo, NightTo, t / night);
            }
            else if ((t -= night) < pauseSeconds)
            {
                Set(Step.MorningComes, round, pauseSeconds, t);
                hour = Mathf.Lerp(NightTo, DawnTo, t / pauseSeconds);
            }
            else
            {
                t -= pauseSeconds;
                Set(Step.TalkAndVote, round, daySeconds, t);
                hour = Mathf.Lerp(DawnTo, DayTo, t / daySeconds);
            }
        }
        if (layout == null)
            return;
        layout.TimeOfDay = hour;
        bool isNight = IsNight(CurrentStep);
        if (isNight != wasNight)
        {
            wasNight = isNight;
            if (isNight)
                layout.RunAllIntoIgloos();
            else
                layout.RunAllOutOfIgloos();
        }
    }

    private void Set(Step step, int round, float seconds, float elapsed)
    {
        CurrentStep = step;
        Round = round;
        StepSeconds = seconds;
        SecondsLeft = Mathf.Max(0f, seconds - elapsed);
    }
}
