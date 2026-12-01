using UnityEngine;
using UnityEngine.Serialization;

// Match clock with the agreed timers (local only: every player runs it from Game's load; host sync
// comes with the match logic). Get ready first (the first day: everyone stands on their slot and
// sees their role, no vote), then night and day in turn with a short pause between them (dusk,
// dawn). Night: choose a target, then use the role. Day: chat and vote in one window, then the vote
// result: the most voted runs to the ice hole and jumps in (user-approved pause, long enough for the
// farthest igloo's ~8.2 s jump) before dusk. Dusk (user-approved 5 s) lets every penguin get into its
// igloo (up to ~4.6 s) before the night's steps start.
// GameLayout.TimeOfDay follows the clock: every segment sweeps its own span of hours, so the light
// moves continuously through the whole match. Penguins run into their igloos when night falls and
// back out to their slots when morning comes. While a target is chosen, GameLayout's target choice
// runs (green outlines on the igloos the player may pick, red on the pick); when it ends, the local
// penguin acts on its pick by itself (GameLayout.StartNightAction; user requirement: no second click), and
// the longest action (~17 s at run speed 2) fits the 20 s role step. During the day, GameLayout's vote runs
// (clicking an igloo votes for it; a counter over each igloo). When every player still in presses Skip
// (user-approved), the day ends at once: the vote result is skipped (nobody is voted out) and dusk starts,
// sweeping from the hour the day had reached. Play mode only.
public sealed class MatchTimeline : MonoBehaviour
{
    public enum Step { GetReady, NightFalls, ChooseTarget, UseRole, MorningComes, TalkAndVote, VoteResult }

    [SerializeField, Min(1f)] private float getReadySeconds = 15f;
    [SerializeField, Min(1f)] private float chooseTargetSeconds = 15f;
    [SerializeField, Min(1f)] private float useRoleSeconds = 20f;
    [SerializeField, Min(1f)] private float daySeconds = 180f;
    [SerializeField, Min(0.5f)] private float duskSeconds = 5f;
    [FormerlySerializedAs("pauseSeconds"), SerializeField, Min(0.5f)] private float dawnSeconds = 3f;
    [SerializeField, Min(0.5f)] private float voteResultSeconds = 9f;

    // Hours each segment sweeps (24-hour clock; DayNightCycle: ~19.5 sunset, 21-4.5 night).
    private const float GetReadyFrom = 10f, GetReadyTo = 16f;
    private const float DuskTo = 21f;
    private const float NightTo = 28f; // 4:00 next morning
    private const float DawnTo = 32f;  // 8:00
    private const float DayTo = 40f;   // 16:00
    private const float ResultTo = 41f; // 17:00

    private GameLayout layout;
    private float started = -1f;
    private bool wasNight;
    private float hour;
    // After a day ended by Skip: that round's dusk starts from the hour the day had reached.
    private int skippedDuskRound = -1;
    private float skippedDuskFrom;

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
        skippedDuskRound = -1;
        if (layout != null && layout.ChoosingTarget)
            layout.EndTargetChoice();
        if (layout != null && layout.Voting)
            layout.EndVote();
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
        if (t < getReadySeconds)
        {
            Set(Step.GetReady, 0, getReadySeconds, t);
            hour = Mathf.Lerp(GetReadyFrom, GetReadyTo, t / getReadySeconds);
        }
        else
        {
            t -= getReadySeconds;
            float night = chooseTargetSeconds + useRoleSeconds;
            float cycle = duskSeconds + night + dawnSeconds + daySeconds + voteResultSeconds;
            int round = Mathf.FloorToInt(t / cycle) + 1;
            t = Mathf.Repeat(t, cycle);
            // The first dusk starts from where getting ready ended; later ones from the end of the day.
            float duskFrom = round == skippedDuskRound ? skippedDuskFrom : round == 1 ? GetReadyTo : ResultTo - 24f;
            if (t < duskSeconds)
            {
                Set(Step.NightFalls, round, duskSeconds, t);
                hour = Mathf.Lerp(duskFrom, DuskTo, t / duskSeconds);
            }
            else if ((t -= duskSeconds) < night)
            {
                if (t < chooseTargetSeconds)
                    Set(Step.ChooseTarget, round, chooseTargetSeconds, t);
                else
                    Set(Step.UseRole, round, useRoleSeconds, t - chooseTargetSeconds);
                hour = Mathf.Lerp(DuskTo, NightTo, t / night);
            }
            else if ((t -= night) < dawnSeconds)
            {
                Set(Step.MorningComes, round, dawnSeconds, t);
                hour = Mathf.Lerp(NightTo, DawnTo, t / dawnSeconds);
            }
            else if ((t -= dawnSeconds) < daySeconds)
            {
                Set(Step.TalkAndVote, round, daySeconds, t);
                hour = Mathf.Lerp(DawnTo, DayTo, t / daySeconds);
            }
            else
            {
                t -= daySeconds;
                Set(Step.VoteResult, round, voteResultSeconds, t);
                hour = Mathf.Lerp(DayTo, ResultTo, t / voteResultSeconds);
            }
        }
        if (layout == null)
            return;
        if (CurrentStep == Step.TalkAndVote && layout.Voting && layout.EveryoneSkipped)
        {
            // Everyone skipped: jump past the rest of the day and the vote result, straight into dusk.
            skippedDuskRound = Round + 1;
            skippedDuskFrom = hour - 24f;
            started -= SecondsLeft + voteResultSeconds;
            Tick();
            return;
        }
        layout.TimeOfDay = hour;
        bool isNight = IsNight(CurrentStep);
        if (isNight != wasNight)
        {
            wasNight = isNight;
            if (isNight)
                layout.RunAllIntoIgloos();
            else
            {
                layout.ClearNightMarks();
                layout.RunAllOutOfIgloos();
            }
        }
        bool voting = CurrentStep == Step.TalkAndVote;
        if (voting != layout.Voting)
        {
            if (voting)
                layout.BeginVote();
            else
            {
                // Strictly more votes than Skip and than anyone else: voted out, it jumps into the ice hole;
                // otherwise (a tie, Skip level or ahead, or everyone skipped) nobody.
                int voted = layout.VoteWinner();
                layout.EndVote();
                if (voted >= 0)
                    layout.Eliminate(voted);
            }
        }
        bool choosing = CurrentStep == Step.ChooseTarget;
        if (choosing != layout.ChoosingTarget)
        {
            if (choosing)
                layout.BeginTargetChoice();
            else
            {
                layout.EndTargetChoice();
                if (CurrentStep == Step.UseRole)
                    layout.StartNightAction();
            }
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
