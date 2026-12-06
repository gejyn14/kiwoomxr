using UnityEngine;

namespace SpatialTrading.Spread
{
    /// <summary>
    /// Tells the <see cref="SpreadWorkspace"/> when the Quest system menu (Meta button, palm pinch) takes or gives back
    /// input focus, from <see cref="OVRManager.InputFocusLost"/> / <see cref="OVRManager.InputFocusAcquired"/> and
    /// <see cref="OnApplicationFocus"/>. The latest report wins, so focus can never be left stuck off by one source.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class FocusGuard : MonoBehaviour
    {
        [SerializeField] private SpreadWorkspace _workspace;

        public SpreadWorkspace Workspace => _workspace;

        public void Configure(SpreadWorkspace workspace) => _workspace = workspace;

        private void Awake()
        {
            if (_workspace == null) _workspace = GetComponent<SpreadWorkspace>();
        }

        private void OnEnable()
        {
            OVRManager.InputFocusLost += OnFocusLost;
            OVRManager.InputFocusAcquired += OnFocusAcquired;
        }

        private void OnDisable()
        {
            OVRManager.InputFocusLost -= OnFocusLost;
            OVRManager.InputFocusAcquired -= OnFocusAcquired;
        }

        private void OnApplicationFocus(bool hasFocus) => Report(hasFocus);

        private void OnFocusLost() => Report(false);

        private void OnFocusAcquired() => Report(true);

        private void Report(bool hasFocus)
        {
            if (_workspace != null) _workspace.SetInputFocus(hasFocus);
        }
    }
}
