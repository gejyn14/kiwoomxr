using System;
using UnityEngine;
using UnityEngine.XR;

namespace SpatialTrading.Spread
{
    /// <summary>
    /// Tells the <see cref="SpreadWorkspace"/> when the Quest system menu (Meta button, right palm pinch) takes or gives
    /// back input focus. While an XR device is running, <see cref="OVRManager.hasInputFocus"/> is the only source, polled
    /// every frame so startup and any missed change correct themselves; window focus is independent of it (the Meta XR
    /// Simulator window, a capture tool, an Android overlay) and is ignored. With no XR device (plain editor or desktop),
    /// <see cref="OnApplicationFocus"/> is the source. Disabling the guard gives focus back.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class FocusGuard : MonoBehaviour
    {
        [SerializeField] private SpreadWorkspace _workspace;

        /// <summary>Input focus from the XR runtime, or null when no XR device is running. Replaced by tests.</summary>
        internal Func<bool?> XrFocus = OvrInputFocus;

        private bool _xrActive;

        public SpreadWorkspace Workspace => _workspace;

        public void Configure(SpreadWorkspace workspace) => _workspace = workspace;

        private static bool? OvrInputFocus() =>
            OVRManager.OVRManagerinitialized && XRSettings.isDeviceActive ? OVRManager.hasInputFocus : (bool?)null;

        private void Awake()
        {
            if (_workspace == null) _workspace = GetComponent<SpreadWorkspace>();
        }

        private void Update()
        {
            var xr = XrFocus();
            if (xr.HasValue)
            {
                _xrActive = true;
                Report(xr.Value);
            }
            else if (_xrActive)
            {
                // The XR session ended: whatever it last reported no longer applies.
                _xrActive = false;
                Report(true);
            }
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (!XrFocus().HasValue) Report(hasFocus);
        }

        private void OnDisable()
        {
            _xrActive = false;
            Report(true);
        }

        private void Report(bool hasFocus)
        {
            if (_workspace != null && _workspace.HasInputFocus != hasFocus) _workspace.SetInputFocus(hasFocus);
        }
    }
}
