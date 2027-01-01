// ModUi 0.2.0 - shared settings window library (https://github.com/GreedyWolves/modui).
// This file is a copy: change it in the modui repository, not in the mod.
using System;
using System.Collections.Generic;
using System.Reflection;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace GreedyWolves.ModUi
{
    // What a mod uses to show its settings. Mods of one family (UiWindowSpec.Family) share one
    // window, each with its own group of pages; a mod alone, or without a family, has its own.
    //
    // Every mod has its own copy of this library, so for the game these are different types. The
    // mods therefore exchange only .NET types (System.Func: the game has a Func<,> too), through a
    // public method of the ModSystem:
    //     public object SharedSettings() => settings?.Share();
    // All of them find the same members and choose the same host, whose window is the only one used.
    // The keys and the choice of the host must not change: players have different versions of the
    // mods. New keys may be added (unknown ones are ignored); anything else needs a new Contract.
    public class UiSettingsWindow
    {
        const int Contract = 1;
        const string MethodName = "SharedSettings";

        readonly ICoreClientAPI capi;
        readonly UiWindowSpec spec;
        readonly UiWindow window;
        readonly Dictionary<string, object> shared;
        readonly Member self;

        // ModSystems with the method, found once.
        List<KeyValuePair<ModSystem, MethodInfo>> candidates;
        // This mod and the others of its family, in the order of the menu.
        List<Member> members;
        Member host;
        bool settled;               // every mod has answered, no need to ask again
        bool disposed;

        public UiSettingsWindow(ICoreClientAPI capi, UiWindowSpec spec)
        {
            this.capi = capi;
            this.spec = spec;
            window = new UiWindow(capi, spec, Sections);
            shared = new Dictionary<string, object>
            {
                ["contract"] = Contract,
                ["family"] = spec.Family,
                ["library"] = UiInfo.Version,
                ["id"] = spec.Id,
                ["order"] = spec.Order,
                ["hotkey"] = spec.HotkeyCode,
                ["group"] = (Func<string>)(() => spec.Group?.Invoke()),
                ["texts"] = (Func<Dictionary<string, string>>)(() => disposed ? null : Pack(spec.Texts(), spec.Icon)),
                ["pages"] = (Func<Dictionary<string, object>[]>)(() => disposed ? null : Pack(spec.Pages())),
                // About the window of this mod only.
                ["isOpen"] = (Func<bool>)(() => !disposed && window.IsOpened()),
                ["refresh"] = (Action)(() => { if (!disposed) window.Refresh(); }),
                // The hotkey of the mod with this id was pressed. False: its pages can't be shown here.
                ["toggle"] = (System.Func<string, bool>)(id => !disposed && window.Toggle(id))
            };
            self = new Member(spec.Id, spec.Order, UiInfo.Version);
            members = new List<Member> { self };
            host = self;
            settled = string.IsNullOrEmpty(spec.Family);
        }

        // For the other mods of the family; returned by SharedSettings() of the ModSystem.
        public object Share() => disposed ? null : shared;

        // The window with the settings of this mod is open, whichever mod draws it.
        public bool IsOpened()
        {
            if (disposed) return false;
            if (window.IsOpened()) return true;
            Link();
            return host != self && host.Try(capi, host.IsOpen, false);
        }

        // The hotkey: opens the window on the pages of this mod, or goes to them when the pages of
        // another mod are shown, or closes the window.
        public void Toggle()
        {
            if (disposed) return;
            Link();
            // The own window stays the way out when the host can't show these pages.
            if (!window.IsOpened() && host != self && host.Try(capi, () => host.Toggle(spec.Id), false)) return;
            window.Toggle(spec.Id);
        }

        // Shows the current settings again, e.g. after a value was changed outside the window.
        public void Refresh()
        {
            if (disposed) return;
            window.Refresh();
            if (host != self) host.Try(capi, () => { host.Refresh(); return true; }, false);
        }

        public void Dispose()
        {
            if (disposed) return;
            window.TryClose();
            window.Dispose();
            // The other mods may still ask; from now on they get "nothing here".
            disposed = true;
        }

        // Finds the other mods of the family and chooses the host. Done when first needed: by then
        // all mods have started. A mod that hasn't (null) is asked again the next time.
        void Link()
        {
            if (settled) return;
            if (candidates == null)
            {
                candidates = new List<KeyValuePair<ModSystem, MethodInfo>>();
                foreach (ModSystem system in capi.ModLoader.Systems)
                {
                    MethodInfo method = system.GetType().GetMethod(MethodName, Type.EmptyTypes);
                    if (method != null && !method.IsStatic && method.ReturnType == typeof(object))
                    {
                        candidates.Add(new KeyValuePair<ModSystem, MethodInfo>(system, method));
                    }
                }
            }

            settled = true;
            members = new List<Member> { self };
            foreach (KeyValuePair<ModSystem, MethodInfo> candidate in candidates)
            {
                object answer = null;
                try
                {
                    answer = candidate.Value.Invoke(candidate.Key, null);
                    if (answer == null) settled = false;
                }
                catch (Exception e)
                {
                    capi.Logger.Warning("[modui] {0}: no settings from {1}: {2}", spec.Id, candidate.Key.GetType().FullName, (e.InnerException ?? e).Message);
                }
                Member member = Member.From(answer as Dictionary<string, object>, Contract, spec.Family);
                if (member != null && !members.Exists(m => m.Id == member.Id)) members.Add(member);
            }
            members.Sort(ByOrder);

            // The newest library draws the window: it knows everything the older ones may send.
            host = members[0];
            foreach (Member member in members)
            {
                if (member.Library > host.Library) host = member;
            }
        }

        // The id decides between equal orders, so every mod gets the same result.
        static int ByOrder(Member a, Member b)
        {
            int result = a.Order.CompareTo(b.Order);
            return result != 0 ? result : string.CompareOrdinal(a.Id, b.Id);
        }

        // The contents of the window: of this mod alone, or of the whole family when it is the host.
        UiSection[] Sections()
        {
            Link();
            var sections = new List<UiSection>();
            foreach (Member member in members)
            {
                UiSection section = null;
                if (member == self)
                {
                    section = new UiSection
                    {
                        Id = spec.Id, HotkeyCode = spec.HotkeyCode, Icon = spec.Icon,
                        Group = spec.Group?.Invoke(), Texts = spec.Texts(), Pages = spec.Pages()
                    };
                }
                else if (host == self) section = member.Try(capi, member.Read, null);
                if (section != null) sections.Add(section);
            }
            return sections.ToArray();
        }

        // To plain types.

        static Dictionary<string, string> Pack(UiTexts texts, string icon) => new Dictionary<string, string>
        {
            ["title"] = texts.Title,
            ["icon"] = icon,
            ["footerLeft"] = texts.FooterLeft,
            ["footerRight"] = texts.FooterRight
        };

        // Not UiPage.Rows: they are classes of this copy of the library.
        static Dictionary<string, object>[] Pack(UiPage[] pages)
        {
            var result = new Dictionary<string, object>[pages.Length];
            for (int i = 0; i < pages.Length; i++)
            {
                UiPage page = pages[i];
                var settings = new Dictionary<string, object>[page.Settings.Length];
                for (int k = 0; k < settings.Length; k++)
                {
                    UiSetting s = page.Settings[k];
                    settings[k] = new Dictionary<string, object>
                    {
                        ["id"] = s.Id, ["name"] = s.Name, ["description"] = s.Description, ["locked"] = s.Locked,
                        ["getOn"] = s.GetOn, ["setOn"] = s.SetOn,
                        ["options"] = s.Options, ["getIndex"] = s.GetIndex, ["setIndex"] = s.SetIndex
                    };
                }
                result[i] = new Dictionary<string, object>
                {
                    ["id"] = page.Id, ["name"] = page.Name, ["icon"] = page.Icon, ["settings"] = settings
                };
            }
            return result;
        }

        // One mod of the family, and everything that is called in it. After its first exception it
        // is left out until the game is restarted: the other mods have to keep working.
        class Member
        {
            public readonly string Id;
            public readonly int Order;
            public readonly Version Library;
            public Func<bool> IsOpen;
            public Action Refresh;
            public System.Func<string, bool> Toggle;
            string hotkey;
            Func<string> group;
            Func<Dictionary<string, string>> texts;
            Func<Dictionary<string, object>[]> pages;
            bool broken;
            ICoreClientAPI capi;

            public Member(string id, int order, string library)
            {
                Id = id;
                Order = order;
                Version.TryParse(library, out Library);
            }

            // Null: not a mod of this family, or one with another contract.
            public static Member From(Dictionary<string, object> data, int contract, string family)
            {
                if (data == null || !(Value(data, "contract") is int c) || c != contract) return null;
                if (!string.Equals(Value(data, "family") as string, family, StringComparison.OrdinalIgnoreCase)) return null;
                if (!(Value(data, "order") is int order)) return null;
                var member = new Member(Value(data, "id") as string, order, Value(data, "library") as string)
                {
                    hotkey = Value(data, "hotkey") as string,
                    group = Value(data, "group") as Func<string>,
                    texts = Value(data, "texts") as Func<Dictionary<string, string>>,
                    pages = Value(data, "pages") as Func<Dictionary<string, object>[]>,
                    IsOpen = Value(data, "isOpen") as Func<bool>,
                    Refresh = Value(data, "refresh") as Action,
                    Toggle = Value(data, "toggle") as System.Func<string, bool>
                };
                bool complete = !string.IsNullOrEmpty(member.Id) && member.Library != null && member.group != null && member.texts != null
                    && member.pages != null && member.IsOpen != null && member.Refresh != null && member.Toggle != null;
                return complete ? member : null;
            }

            static object Value(Dictionary<string, object> data, string key) => data.TryGetValue(key, out object value) ? value : null;

            public T Try<T>(ICoreClientAPI api, Func<T> call, T otherwise)
            {
                if (broken) return otherwise;
                capi = api;
                try
                {
                    return call();
                }
                catch (Exception e)
                {
                    broken = true;
                    api.Logger.Warning("[modui] The settings of '{0}' are left out of the shared window: {1}", Id, e);
                    return otherwise;
                }
            }

            // Null: the mod has already been disposed.
            public UiSection Read()
            {
                Dictionary<string, string> t = texts();
                Dictionary<string, object>[] packed = pages();
                if (t == null || packed == null) return null;

                string title = t["title"];
                var section = new UiSection
                {
                    Id = Id, HotkeyCode = hotkey, Group = group() ?? title, Pages = new UiPage[packed.Length],
                    Texts = new UiTexts { Title = title }
                };
                t.TryGetValue("icon", out section.Icon);
                t.TryGetValue("footerLeft", out section.Texts.FooterLeft);
                t.TryGetValue("footerRight", out section.Texts.FooterRight);

                for (int i = 0; i < packed.Length; i++)
                {
                    Dictionary<string, object> page = packed[i];
                    var settings = new List<UiSetting>();
                    foreach (Dictionary<string, object> data in (Dictionary<string, object>[])page["settings"])
                    {
                        UiSetting setting = ReadSetting(data);
                        if (setting != null) settings.Add(setting);
                    }
                    section.Pages[i] = new UiPage
                    {
                        Id = (string)page["id"], Name = (string)page["name"], Icon = Value(page, "icon") as string, Settings = settings.ToArray()
                    };
                }
                return section;
            }

            // Null: a kind of setting this version doesn't know.
            UiSetting ReadSetting(Dictionary<string, object> data)
            {
                string id = (string)data["id"], name = (string)data["name"];
                string description = Value(data, "description") as string ?? "", locked = Value(data, "locked") as string;
                if (Value(data, "getOn") is Func<bool> getOn && Value(data, "setOn") is Action<bool> setOn)
                {
                    return UiSetting.Switch(id, name, description, () => Try(capi, getOn, false),
                        on => Try(capi, () => { setOn(on); return true; }, false), locked);
                }
                if (Value(data, "options") is string[] options && options.Length > 0
                    && Value(data, "getIndex") is Func<int> getIndex && Value(data, "setIndex") is Action<int> setIndex)
                {
                    return UiSetting.Choice(id, name, description, options, () => Math.Clamp(Try(capi, getIndex, 0), 0, options.Length - 1),
                        i => Try(capi, () => { setIndex(i); return true; }, false), locked);
                }
                return null;
            }
        }
    }
}
