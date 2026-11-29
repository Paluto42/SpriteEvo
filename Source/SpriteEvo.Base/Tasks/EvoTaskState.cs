using System.Collections.Generic;

namespace SpriteEvo.Threading
{
    public class EvoTaskState
    {
        string currentStep;
        Dictionary<string, float> timers = [];

        public string Step
        {
            get { return currentStep; }
            set { currentStep = value; }
        }

        public Dictionary<string, float> Timers
        {
            get { return timers; }
            set { timers = value ?? []; }
        }

        public bool At(string step)
        {
            return currentStep == step;
        }

        public bool EnterIfEmpty(string initialStep)
        {
            if (!string.IsNullOrEmpty(currentStep)) return false;

            currentStep = initialStep;
            return true;
        }

        public void MoveTo(string nextStep)
        {
            currentStep = nextStep;
        }

        public float GetRemaining(string timerKey, float defaultSeconds)
        {
            if (string.IsNullOrEmpty(timerKey)) return defaultSeconds;

            if (timers.TryGetValue(timerKey, out float remaining)) return remaining;

            return defaultSeconds;
        }

        public void SetRemaining(string timerKey, float remainingSeconds)
        {
            if (string.IsNullOrEmpty(timerKey)) return;

            timers[timerKey] = remainingSeconds;
        }

        public void ClearTimer(string timerKey)
        {
            if (string.IsNullOrEmpty(timerKey)) return;

            timers.Remove(timerKey);
        }

        public void Reset()
        {
            currentStep = null;
            timers.Clear();
        }
    }
}
