using System;
using UnityEngine;

namespace SpatialTrading.Spread
{
    /// <summary>The menu's 앱 종료. A field, so tests can stand in for <see cref="Application.Quit()"/>.</summary>
    public static class AppQuit
    {
        public static Action Quit = Application.Quit;
    }
}
