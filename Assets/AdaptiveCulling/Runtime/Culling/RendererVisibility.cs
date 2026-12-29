using System;
using System.Collections.Generic;
using UnityEngine;

namespace AdaptiveCulling.Culling
{
    /// <summary>Why a renderer is currently hidden by one of the script-driven culling methods.</summary>
    [Flags]
    public enum HideReason : byte
    {
        None = 0,
        Portal = 1 << 0,
        Distance = 1 << 1,
    }

    /// <summary>
    /// Combines the hide requests of the script-driven culling methods (portal and distance culling)
    /// so they never undo each other: a renderer is shown only when no method wants it hidden.
    /// Uses <see cref="Renderer.forceRenderingOff"/>, which the GPU Resident Drawer respects.
    /// </summary>
    public static class RendererVisibility
    {
        private static readonly Dictionary<Renderer, HideReason> s_Hidden = new Dictionary<Renderer, HideReason>(4096);

        /// <summary>Adds or removes <paramref name="reason"/> for <paramref name="renderer"/> and updates its visibility.</summary>
        public static void SetHidden(Renderer renderer, HideReason reason, bool hidden)
        {
            if (renderer == null) return;

            s_Hidden.TryGetValue(renderer, out HideReason current);
            HideReason updated = hidden ? current | reason : current & ~reason;
            if (updated == current) return;

            if (updated == HideReason.None) s_Hidden.Remove(renderer);
            else s_Hidden[renderer] = updated;

            renderer.forceRenderingOff = updated != HideReason.None;
        }

        /// <summary>Returns why <paramref name="renderer"/> is currently hidden (None when it is shown).</summary>
        public static HideReason GetReason(Renderer renderer)
        {
            return s_Hidden.TryGetValue(renderer, out HideReason reason) ? reason : HideReason.None;
        }

        /// <summary>Clears all hide requests (called when a scene is loaded).</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Clear()
        {
            s_Hidden.Clear();
        }
    }
}
