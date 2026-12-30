using NuclearOption.Networking;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Vortex.StrikeCrew
{
    internal sealed partial class Fs20CrewSelector
    {
        private const int PageSize = 3;
        private const float Step = 34f;
        private readonly Button[] choose = new Button[PageSize];
        private readonly TMP_Text[] names = new TMP_Text[PageSize], ready = new TMP_Text[2];
        private readonly Fs20Multicrew.Candidate[] shown = new Fs20Multicrew.Candidate[PageSize];
        private Button quick, accept, decline, back, next, withdraw;
        private TMP_Text quickLabel, cancelLabel;
        private int page;
        private float listHeight, refreshTime;
        private uint lastOther;
        private bool lastMatched;

        private static void Position(Transform item, float left, float right, int slot)
        {
            float top = -77f - slot * Step;
            Place((RectTransform)item, left, right, 1f, 1f, new Vector2(2f, top - Step + 4f), new Vector2(-2f, top));
        }

        private static TMP_Text Fit(TMP_Text label)
        {
            label.enableWordWrapping = false;
            label.enableAutoSizing = true;
            label.fontSizeMax = 18;
            label.fontSizeMin = 13;
            label.overflowMode = TextOverflowModes.Ellipsis;
            label.richText = false;
            return label;
        }

        private void BuildCrewList(Button template, TMP_Text style)
        {
            Button Action(string title, UnityEngine.Events.UnityAction click)
            {
                var button = RoleButton(title, template, style, click);
                Fit(button.GetComponentInChildren<TMP_Text>(true));
                button.gameObject.SetActive(false);
                return button;
            }
            cancelLabel = Fit(cancel.GetComponentInChildren<TMP_Text>(true));
            for (int i = 0; i < PageSize; i++)
            {
                int index = i;
                names[i] = Fit(Label(MakeRect("Crew name " + i, panel), style, ""));
                names[i].alignment = TextAlignmentOptions.MidlineLeft;
                choose[i] = Action("Choose " + i, () => Fs20Multicrew.Instance?.Invite(shown[index]));
                Position(choose[i].transform, .67f, 1f, i);
                if (i >= 2) continue;
                ready[i] = Fit(Label(MakeRect("Ready " + i, panel), style, "READY"));
                ready[i].alignment = TextAlignmentOptions.MidlineRight;
                ready[i].color = new Color(.52f, .91f, .51f);
                Position(ready[i].transform, .77f, 1f, i);
            }
            quick = Action("Quick Match", () => Fs20Multicrew.Instance?.ToggleQuick());
            quickLabel = quick.GetComponentInChildren<TMP_Text>(true);
            back = Action("<", () => { page--; refreshTime = 0; });
            next = Action(">", () => { page++; refreshTime = 0; });
            accept = Action("Accept", () => Fs20Multicrew.Instance?.Answer(true));
            decline = Action("Decline", () => Fs20Multicrew.Instance?.Answer(false));
            withdraw = Action("Withdraw", () => Fs20Multicrew.Instance?.Answer(false));
            Position(accept.transform, 0f, .5f, 1);
            Position(decline.transform, .5f, 1f, 1);
            Position(withdraw.transform, 0f, 1f, 1);
            SetRoleTint(decline, false);
            SetRoleTint(withdraw, false);
        }

        private float RefreshCrewList(Fs20Multicrew crew, ref string message)
        {
            if (!quick) return 0;
            bool browse = crew && crew.Browsing;
            bool pending = crew && crew.PendingChoice;
            bool matched = crew && crew.IsMatched;
            int count = browse ? crew.Candidates.Count : 0;
            int pages = Mathf.Max(1, (count + PageSize - 1) / PageSize);
            page = Mathf.Clamp(page, 0, pages - 1);
            int rows = Mathf.Min(PageSize, count - page * PageSize);
            uint other = crew ? crew.OtherPlayer : 0;
            bool refresh = other != lastOther || matched != lastMatched || Time.unscaledTime >= refreshTime;
            lastOther = other;
            lastMatched = matched;
            if (refresh) refreshTime = Time.unscaledTime + .75f;

            cancelLabel.text = matched ? "Leave crew" : "Cancel";
            SetActive(accept.gameObject, pending && crew.Incoming);
            SetActive(decline.gameObject, pending && crew.Incoming);
            SetActive(withdraw.gameObject, pending && !crew.Incoming);
            SetActive(quick.gameObject, browse);
            SetActive(next.gameObject, pages > 1);
            SetActive(back.gameObject, pages > 1);
            if (browse)
            {
                if (count == 0 && (message == "Available pilots" || message == "Available WSOs"))
                    message = crew.QueuedAsWso ? "Waiting for a pilot…" : "Waiting for a WSO…";
                if (pages > 1) message += $"   {page + 1}/{pages}";
                quickLabel.text = crew.Quick ? "Stop search" : "Quick Match";
                if (pages > 1)
                {
                    Position(back.transform, 0, .18f, rows);
                    Position(next.transform, .82f, 1, rows);
                    back.interactable = page > 0;
                    next.interactable = page + 1 < pages;
                }
                Position(quick.transform, pages > 1 ? .18f : 0f, pages > 1 ? .82f : 1f, rows);
            }
            for (int i = 0; i < PageSize; i++)
            {
                bool selectable = i < rows;
                bool visible = selectable || matched && i < 2 || pending && i == 0;
                SetActive(choose[i].gameObject, selectable);
                if (i < 2) SetActive(ready[i].gameObject, matched);
                SetActive(names[i].gameObject, visible);
                var entry = selectable ? crew.Candidates[page * PageSize + i] : default;
                bool changed = shown[i].Id != entry.Id;
                shown[i] = entry;
                if (!visible || !refresh && !changed) continue;
                Position(names[i].transform, 0, selectable ? .67f : matched ? .77f : 1, i);
                if (selectable)
                {
                    names[i].text = Fs20Multicrew.CrewName(entry.Id);
                    choose[i].GetComponentInChildren<TMP_Text>(true).text = crew.QueuedAsWso ? "Join" : "Invite";
                }
                else if (matched)
                {
                    bool self = (i == 1) == crew.QueuedAsWso;
                    uint id = self && GameManager.GetLocalPlayer(out Player local) ? local.NetId : other;
                    names[i].text = (i == 0 ? "Pilot  " : "WSO    ") + Fs20Multicrew.CrewName(id);
                }
                else names[i].text = Fs20Multicrew.CrewName(other);
            }
            return Step * (browse ? rows + 1 : matched || pending ? 2 : 0);
        }
    }
}
