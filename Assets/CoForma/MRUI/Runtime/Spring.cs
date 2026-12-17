using System;
using UnityEngine;

namespace CoForma.MRUI
{
    /// <summary>
    /// Damped spring parameterised like SwiftUI's <c>.spring(response:dampingFraction:)</c>: response is the
    /// period (s) of the undamped oscillation, damping 1 = no overshoot, &lt; 1 = gentle bounce. Retargeting
    /// mid-flight keeps the current velocity, which is what makes Apple-style interrupted animations feel fluid.
    /// </summary>
    [Serializable]
    public struct Spring
    {
        public float response;
        public float damping;
        [NonSerialized] public float value;
        [NonSerialized] public float velocity;
        [NonSerialized] public float target;

        public Spring(float response, float damping, float value = 0f)
        {
            this.response = response;
            this.damping = damping;
            this.value = value;
            target = value;
            velocity = 0f;
        }

        public bool IsSettled => Mathf.Abs(value - target) < 1e-4f && Mathf.Abs(velocity) < 1e-3f;

        public void Snap(float v)
        {
            value = target = v;
            velocity = 0f;
        }

        public float Step(float dt)
        {
            if (dt <= 0f) return value;
            if (IsSettled)
            {
                value = target;
                velocity = 0f;
                return value;
            }
            float w = 2f * Mathf.PI / Mathf.Max(response, 1e-3f);
            float k = w * w;
            float c = 2f * damping * w;
            int steps = Mathf.CeilToInt(dt / 0.004f);
            float h = dt / steps;
            for (int i = 0; i < steps; i++)
            {
                float a = k * (target - value) - c * velocity;
                velocity += a * h;
                value += velocity * h;
            }
            return value;
        }
    }

    public static class Ease
    {
        /// <summary>Smoothstep of x between a and b (works for a &gt; b too).</summary>
        public static float Step(float a, float b, float x)
        {
            float t = Mathf.Clamp01((x - a) / (b - a));
            return t * t * (3f - 2f * t);
        }
    }
}
