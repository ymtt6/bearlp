using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace bearlp
{
    internal sealed partial class ThemeSideNav
    {
        private const string OrderingDragFormat = "bearlp.NavigationOrder.Token.v1";
        private readonly Dictionary<ThemeNavItem, string> orderingKeys = new Dictionary<ThemeNavItem, string>();
        private string orderingProfile, orderingToken;
        private ThemeNavItem orderingCandidate, orderingDragged, orderingSuppressedClick;
        private Point orderingMouseDownScreen, orderingPointerScreen;
        private int orderingInsertIndex = -1, orderingScrollDirection;
        private Timer orderingScrollTimer;
        private ContextMenuStrip orderingMenu;
        private bool orderingInitialized;

        internal string[] DisplayOrder
        {
            get { return DisplayItems().Select(item => orderingKeys[item]).ToArray(); }
        }

        private ThemeNavItem[] DisplayItems()
        {
            return list.Controls.Cast<Control>().OfType<ThemeNavItem>()
                .Where(item => orderingKeys.ContainsKey(item)).ToArray();
        }

        private void InitializeOrdering()
        {
            if (orderingInitialized) return;
            orderingInitialized = true;
            list.AutoScroll = true;
            list.AllowDrop = true;
            list.DragEnter += OrderingDragOver;
            list.DragOver += OrderingDragOver;
            list.DragDrop += OrderingDragDrop;
            list.DragLeave += OrderingDragLeave;
            list.Paint += PaintOrderingInsertion;
            list.ClientSizeChanged += delegate { ResizeItems(); };
            orderingMenu = new ContextMenuStrip();
            orderingMenu.Items.Add(UiText.Get("恢复默认导航顺序"), null, delegate { RestoreDefaultOrder(); });
            orderingMenu.Opening += delegate(object sender, System.ComponentModel.CancelEventArgs e)
            { e.Cancel = orderingProfile == null; };
            ContextMenuStrip = list.ContextMenuStrip = orderingMenu;
            orderingScrollTimer = new Timer { Interval = 90 };
            orderingScrollTimer.Tick += delegate
            {
                if (orderingDragged == null || orderingScrollDirection == 0) { orderingScrollTimer.Stop(); return; }
                int current = -list.AutoScrollPosition.Y;
                list.AutoScrollPosition = new Point(0, Math.Max(0, current + orderingScrollDirection * UiDpi.Scale(this, 20)));
                SetOrderingInsertion(InsertionAt(orderingPointerScreen));
            };
            Disposed += delegate { orderingScrollTimer.Dispose(); orderingMenu.Dispose(); };
        }

        private void AttachOrdering(ThemeNavItem item)
        {
            if (orderingKeys.ContainsKey(item)) return;
            orderingKeys.Add(item, item.OrderKey);
            item.AllowDrop = true;
            item.ContextMenuStrip = orderingMenu;
            item.AccessibleDescription = UiText.Get("可拖动调整导航顺序；右键恢复默认顺序。");
            item.MouseDown += OrderingMouseDown;
            item.MouseMove += OrderingMouseMove;
            item.MouseUp += delegate { orderingCandidate = null; };
            item.DragEnter += OrderingDragOver;
            item.DragOver += OrderingDragOver;
            item.DragDrop += OrderingDragDrop;
            item.DragLeave += OrderingDragLeave;
            item.QueryContinueDrag += delegate(object sender, QueryContinueDragEventArgs e)
            {
                if (e.EscapePressed || orderingToken == null) e.Action = DragAction.Cancel;
                if (e.Action == DragAction.Cancel) ClearOrderingDrag();
            };
        }

        internal void EnableOrdering(string profile)
        {
            if (!NavOrderStore.ValidProfile(profile)) return;
            ClearOrderingDrag();
            orderingProfile = profile;
            ApplyDisplayOrder(NavOrderStore.Load(profile, DefaultOrderingKeys()));
        }

        private string[] DefaultOrderingKeys()
        {
            return entries.Where(item => orderingKeys.ContainsKey(item)).Select(item => orderingKeys[item]).ToArray();
        }

        private void ApplyDisplayOrder(IEnumerable<string> preferred)
        {
            string[] order = NavOrderStore.Reconcile(preferred, DefaultOrderingKeys());
            int scroll = -list.AutoScrollPosition.Y;
            list.SuspendLayout();
            try
            {
                for (int index = 0; index < order.Length; index++)
                {
                    string key = order[index];
                    var item = entries.FirstOrDefault(candidate => orderingKeys.ContainsKey(candidate) && orderingKeys[candidate] == key);
                    if (item != null) list.Controls.SetChildIndex(item, index);
                }
            }
            finally { list.ResumeLayout(true); }
            ResizeItems();
            list.AutoScrollPosition = new Point(0, scroll);
            list.Invalidate();
        }

        // displayIndex is the final visual index; Count also means append at the end.
        internal bool MoveDisplayItem(string key, int displayIndex)
        {
            if (orderingProfile == null) return false;
            ThemeNavItem[] visual = DisplayItems();
            if (displayIndex < 0 || displayIndex > visual.Length) return false;
            int oldIndex = Array.FindIndex(visual, item => orderingKeys[item] == key);
            if (oldIndex < 0) return false;
            int target = Math.Min(displayIndex, visual.Length - 1);
            if (oldIndex == target) return false;
            var order = visual.ToList();
            ThemeNavItem moving = order[oldIndex];
            order.RemoveAt(oldIndex);
            order.Insert(target, moving);
            ApplyDisplayOrder(order.Select(item => orderingKeys[item]));
            NavOrderStore.Save(orderingProfile, DisplayOrder);
            return true;
        }

        internal void RestoreDefaultOrder()
        {
            ClearOrderingDrag();
            ApplyDisplayOrder(DefaultOrderingKeys());
            if (orderingProfile != null) NavOrderStore.Clear(orderingProfile);
        }

        private bool OrderingClickAllowed(ThemeNavItem item)
        {
            if (!ReferenceEquals(orderingSuppressedClick, item)) return true;
            orderingSuppressedClick = null;
            return false;
        }

        private void OrderingMouseDown(object sender, MouseEventArgs e)
        {
            orderingSuppressedClick = null;
            orderingCandidate = null;
            var item = sender as ThemeNavItem;
            if (e.Button != MouseButtons.Left || orderingProfile == null || item == null || !item.Enabled) return;
            orderingCandidate = item;
            orderingMouseDownScreen = item.PointToScreen(e.Location);
        }

        private bool PassedOrderingThreshold(Point current)
        {
            int distance = Math.Max(UiDpi.Scale(this, 4), Math.Max(SystemInformation.DragSize.Width, SystemInformation.DragSize.Height) / 2);
            return Math.Abs(current.X - orderingMouseDownScreen.X) >= distance || Math.Abs(current.Y - orderingMouseDownScreen.Y) >= distance;
        }

        private void OrderingMouseMove(object sender, MouseEventArgs e)
        {
            ThemeNavItem item = orderingCandidate;
            if (item == null || !ReferenceEquals(sender, item) || e.Button != MouseButtons.Left || !item.Enabled) return;
            if (!PassedOrderingThreshold(item.PointToScreen(e.Location))) return;
            orderingCandidate = null;
            IDataObject data = CreateOrderingDragData(item);
            if (data == null) return;
            orderingSuppressedClick = item;
            try
            {
                item.Capture = false;
                item.DoDragDrop(data, DragDropEffects.Move);
            }
            catch { } // A canceled/failed OLE session leaves the visual and logical order intact.
            finally { ClearOrderingDrag(); }
        }

        private IDataObject CreateOrderingDragData(ThemeNavItem item)
        {
            if (orderingProfile == null || item == null || !item.Enabled || !orderingKeys.ContainsKey(item)) return null;
            ClearOrderingDrag();
            orderingDragged = item;
            orderingToken = Guid.NewGuid().ToString("N");
            var data = new DataObject();
            data.SetData(OrderingDragFormat, false, orderingToken);
            return data;
        }

        private bool OwnOrderingDrag(IDataObject data)
        {
            if (orderingProfile == null || orderingDragged == null || orderingToken == null || !orderingDragged.Enabled || data == null) return false;
            try
            {
                return data.GetDataPresent(OrderingDragFormat, false) &&
                    string.Equals(data.GetData(OrderingDragFormat, false) as string, orderingToken, StringComparison.Ordinal);
            }
            catch { return false; }
        }

        private int InsertionAt(Point screen)
        {
            Point local = list.PointToClient(screen);
            ThemeNavItem[] visual = DisplayItems();
            for (int index = 0; index < visual.Length; index++)
                if (local.Y < visual[index].Top + visual[index].Height / 2) return index;
            return visual.Length;
        }

        private void OrderingDragOver(object sender, DragEventArgs e)
        {
            Point screen = new Point(e.X, e.Y);
            Point local = list.PointToClient(screen);
            if (!OwnOrderingDrag(e.Data) || (e.AllowedEffect & DragDropEffects.Move) == 0 || !list.ClientRectangle.Contains(local))
            {
                e.Effect = DragDropEffects.None;
                SetOrderingInsertion(-1);
                orderingScrollDirection = 0;
                orderingScrollTimer.Stop();
                return;
            }
            e.Effect = DragDropEffects.Move;
            orderingPointerScreen = screen;
            SetOrderingInsertion(InsertionAt(screen));
            int edge = UiDpi.Scale(this, 26);
            orderingScrollDirection = local.Y < edge ? -1 : local.Y >= list.ClientSize.Height - edge ? 1 : 0;
            if (orderingScrollDirection == 0) orderingScrollTimer.Stop();
            else orderingScrollTimer.Start();
        }

        private void OrderingDragDrop(object sender, DragEventArgs e)
        {
            if (!OwnOrderingDrag(e.Data) || (e.AllowedEffect & DragDropEffects.Move) == 0 ||
                !list.ClientRectangle.Contains(list.PointToClient(new Point(e.X, e.Y))))
            {
                e.Effect = DragDropEffects.None;
                ClearOrderingDrag();
                return;
            }
            ThemeNavItem item = orderingDragged;
            int oldIndex = Array.IndexOf(DisplayItems(), item);
            int insertion = InsertionAt(new Point(e.X, e.Y));
            int target = insertion > oldIndex ? insertion - 1 : insertion;
            MoveDisplayItem(orderingKeys[item], target);
            e.Effect = DragDropEffects.Move;
            ClearOrderingDrag();
        }

        private void OrderingDragLeave(object sender, EventArgs e)
        {
            SetOrderingInsertion(-1);
            orderingScrollDirection = 0;
            orderingScrollTimer.Stop();
        }

        private void SetOrderingInsertion(int index)
        {
            orderingInsertIndex = index;
            list.Invalidate();
        }

        private void ClearOrderingDrag()
        {
            orderingToken = null;
            orderingDragged = null;
            orderingCandidate = null;
            orderingScrollDirection = 0;
            if (orderingScrollTimer != null) orderingScrollTimer.Stop();
            SetOrderingInsertion(-1);
        }

        private void PaintOrderingInsertion(object sender, PaintEventArgs e)
        {
            if (orderingInsertIndex < 0 || orderingDragged == null) return;
            ThemeNavItem[] visual = DisplayItems();
            if (visual.Length == 0) return;
            int y;
            if (orderingInsertIndex == 0) y = visual[0].Top - Math.Max(1, visual[0].Margin.Top / 2);
            else if (orderingInsertIndex >= visual.Length) y = visual[visual.Length - 1].Bottom + Math.Max(1, visual[visual.Length - 1].Margin.Bottom / 2);
            else y = (visual[orderingInsertIndex - 1].Bottom + visual[orderingInsertIndex].Top) / 2;
            if (y < 0 || y >= list.ClientSize.Height) return;
            using (var pen = new Pen(Color.FromArgb(132, 211, 255), Math.Max(1, UiDpi.Scale(this, 2))))
                e.Graphics.DrawLine(pen, list.Padding.Left, y, Math.Max(list.Padding.Left, list.ClientSize.Width - list.Padding.Right - 1), y);
        }
    }
}
