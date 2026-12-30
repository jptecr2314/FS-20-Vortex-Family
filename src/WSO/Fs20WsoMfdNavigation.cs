using UnityEngine;

namespace Vortex.StrikeCrew
{
    internal enum Fs20WsoMfdKey { Up, Down, Left, Right, Open, Back }

    internal sealed class Fs20WsoMfdNavigation
    {
        private readonly Fs20WsoDisplay display;
        internal void Activate(int side, UnityEngine.Vector2Int at) => display.Activate(side,at.x,at.y);
        private readonly int[] shown = { 0, 3 };
        private int screen, highlighted;
        private bool pageOpen, focused;
        private Vector3Int previousAxes;

        internal Fs20WsoMfdNavigation(Fs20WsoDisplay display) => this.display = display;

        internal void Update(Rewired.Player input, bool enabled)
        {
            if (input == null || !enabled)
            {
                if (focused) display.SetNavigation(-1, highlighted, pageOpen);
                focused = false;
                return;
            }

            // Reuse the player's mapped pitch, roll and yaw inputs in the rear cockpit.
            var axes = new Vector3Int(Direction(input.GetAxisRaw("Roll")),
                Direction(input.GetAxisRaw("Pitch")), Direction(input.GetAxisRaw("Yaw")));
            if (!focused)
            {
                focused = true;
                previousAxes = axes;
                RenderFocus();
                return;
            }

            var previous = previousAxes;
            previousAxes = axes;
            if (axes.z < 0 && previous.z >= 0) Handle(Fs20WsoMfdKey.Back);
            else if (axes.x < 0 && previous.x >= 0) Handle(Fs20WsoMfdKey.Left);
            else if (axes.x > 0 && previous.x <= 0) Handle(Fs20WsoMfdKey.Right);
            else if (axes.y > 0 && previous.y <= 0) Handle(Fs20WsoMfdKey.Up);
            else if (axes.y < 0 && previous.y >= 0) Handle(Fs20WsoMfdKey.Down);
            else if (axes.z > 0 && previous.z <= 0) Handle(Fs20WsoMfdKey.Open);
        }

        internal void Select(int monitor, int page)
        {
            screen = monitor;
            highlighted = page;
            Handle(Fs20WsoMfdKey.Open);
        }

        internal int Step(int monitor, int delta)
        {
            Select(monitor, (shown[monitor] + delta + 4) % 4);
            return highlighted;
        }

        internal void Handle(Fs20WsoMfdKey action)
        {
            switch (action)
            {
                case Fs20WsoMfdKey.Left:
                case Fs20WsoMfdKey.Right:
                    screen = action == Fs20WsoMfdKey.Left ? 0 : 1;
                    highlighted = shown[screen];
                    pageOpen = false;
                    break;
                case Fs20WsoMfdKey.Up:
                case Fs20WsoMfdKey.Down:
                    highlighted = (highlighted + (action == Fs20WsoMfdKey.Up ? 3 : 1)) % 4;
                    pageOpen = false;
                    break;
                case Fs20WsoMfdKey.Open:
                    shown[screen] = highlighted;
                    display.SetPage(screen, highlighted);
                    pageOpen = true;
                    break;
                case Fs20WsoMfdKey.Back:
                    highlighted = shown[screen];
                    pageOpen = false;
                    break;
            }
            RenderFocus();
        }

        private void RenderFocus() => display.SetNavigation(screen, highlighted, pageOpen);

        private static int Direction(float axis) => axis >= .55f ? 1 : axis <= -.55f ? -1 : 0;
    }
}
