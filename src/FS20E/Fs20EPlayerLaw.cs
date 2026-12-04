using UnityEngine;
using Japensou.NuclearOption.VortexConventional;

// Player-only outer loop. The game's FBW still runs the rate servos, trim and
// actuator mixing. This layer works in body axes and uses wind-relative flow.
internal sealed class Fs20EPlayerLaw
{
    const float ObservationSeconds = .12f;
    bool sampled;
    float pitchRateUp;
    float pathRateUp;
    float rollTransport;
    float yawRateRequest;

    internal void Reset()
    {
        sampled = false;
        yawRateRequest = 0f;
    }

    internal float ObserveIncidence(Vector3 flow, Vector3 acceleration, Vector3 rates,
        float alpha, float maxAlpha, float dt)
    {
        // Subtract the body-axis transport terms from dv/dt. During rolling
        // flight, a sideways flow component also changes the longitudinal AoA.
        float denominator = Mathf.Max(900f, flow.y * flow.y + flow.z * flow.z);
        float measuredPath = (flow.z * acceleration.y - flow.y * acceleration.z) / denominator;
        float measuredTransport = -flow.x * (flow.z * rates.z + flow.y * rates.y) / denominator;
        float weight = sampled ? 1f - Mathf.Exp(-dt / ObservationSeconds) : 1f;
        pitchRateUp = Mathf.Lerp(pitchRateUp, -rates.x, weight);
        pathRateUp = Mathf.Lerp(pathRateUp, measuredPath, weight);
        rollTransport = Mathf.Lerp(rollTransport, measuredTransport, weight);
        sampled = true;
        float incidenceRate = pitchRateUp - pathRateUp - rollTransport;
        // Dampen fast body motion separately. Keeping it out of the path
        // estimate avoids feeding that motion back into the AoA reference.
        float fastPitchRate = -rates.x - pitchRateUp;
        // A rapid body-axis projection change is useful to predict incidence.
        // Grant limited pitch feed-forward for it while the wing is rolling.
        return pathRateUp + .20f * rollTransport + .95f * (maxAlpha - alpha) * Mathf.Deg2Rad -
            .25f * incidenceRate - .30f * fastPitchRate;
    }

    internal static float PitchDemand(float input, float speed, float airDensity, float limit, float gravityG,
        float measuredG, float fullRate, Vector3 flow)
    {
        if (input >= 0f) return input;
        // At low dynamic pressure keep the native stick-to-rate response. Once
        // there is enough lift, ask for a share of the mass-adjusted load budget.
        float equivalentSpeed = Fs20FlightEnvelope.EquivalentSpeed(speed, airDensity);
        float loadWeight = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(140f, 200f, equivalentSpeed));
        float pull = Mathf.Clamp01(-input);
        float desiredG = Mathf.Lerp(gravityG, limit, pull);
        float correction = Mathf.Clamp(.22f * (desiredG - measuredG), -.65f, .65f) * pull;
        float radiusFactor = flow.z / Mathf.Max(900f, flow.y * flow.y + flow.z * flow.z);
        float loadRate = (desiredG + correction - gravityG) * 9.81f * radiusFactor;
        float loadPull = Mathf.Clamp(loadRate / Mathf.Max(.01f, fullRate), 0f, pull);
        return -Mathf.Lerp(pull, loadPull, loadWeight);
    }

    internal float CoordinateYaw(Vector3 flow, Vector3 rates, Vector3 gravity, bool enabled, float dt)
    {
        if (!enabled || flow.z < 35f)
        {
            yawRateRequest = 0f;
            return 0f;
        }

        // Roll about a nose pointing outside the trajectory introduces sideslip.
        // Anticipate it from measured roll and use the remaining slip as feedback.
        float beta = Mathf.Atan2(flow.x, new Vector2(flow.y, flow.z).magnitude);
        float coordination = Fs20NAYawController.CoordinatedRate(flow, rates, gravity) + 1.9f * beta;
        float flowWeight = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.55f, .82f, flow.normalized.z));
        float authority = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(35f, 70f, flow.z)) * flowWeight;
        float target = Mathf.Clamp(coordination, -.75f, .75f) * authority;
        yawRateRequest = Mathf.MoveTowards(yawRateRequest, target, 4f * dt);
        return yawRateRequest;
    }
}
