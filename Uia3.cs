using System;
using System.Drawing;
using System.Runtime.InteropServices;

namespace TaskbarVolumeScroll
{
    internal static class Uia3
    {
        public const int TreeScope_Descendants = 4;

        public const int UIA_ButtonControlTypeId = 50000;
        public const int UIA_ListItemControlTypeId = 50007;
        public const int UIA_MenuItemControlTypeId = 50011;
        public const int UIA_ImageControlTypeId = 50006;

        [StructLayout(LayoutKind.Sequential)]
        public struct tagPOINT
        {
            public int x;
            public int y;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct tagRECT
        {
            public int left;
            public int top;
            public int right;
            public int bottom;

            public Rectangle ToRectangle()
            {
                if (right <= left || bottom <= top)
                {
                    return Rectangle.Empty;
                }
                return Rectangle.FromLTRB(left, top, right, bottom);
            }
        }

        [ComImport, Guid("ff48dba4-60ef-4201-aa87-54103eef594e")]
        public class CUIAutomation
        {
        }

        [ComImport, Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IUIAutomation
        {
            void CompareElements();
            void CompareRuntimeIds();
            void GetRootElement(out IUIAutomationElement root);
            void ElementFromHandle(IntPtr hwnd, out IUIAutomationElement element);
            void ElementFromPoint(tagPOINT pt, out IUIAutomationElement element);
            void GetFocusedElement();
            void GetRootElementBuildCache();
            void ElementFromHandleBuildCache();
            void ElementFromPointBuildCache();
            void GetFocusedElementBuildCache();
            void CreateTreeWalker();
            void get_ControlViewWalker(out IUIAutomationTreeWalker walker);
            void get_ContentViewWalker(out IUIAutomationTreeWalker walker);
            void get_RawViewWalker(out IUIAutomationTreeWalker walker);
            void get_RawViewCondition(out IUIAutomationCondition cond);
            void get_ControlViewCondition(out IUIAutomationCondition cond);
            void get_ContentViewCondition(out IUIAutomationCondition cond);
            void CreateCacheRequest();
            void CreateTrueCondition(out IUIAutomationCondition cond);
        }

        [ComImport, Guid("352ffba8-0973-437c-a61f-f64cafd81df9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IUIAutomationCondition
        {
        }

        [ComImport, Guid("4042c624-389c-4afc-a630-9df854a541fc"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IUIAutomationTreeWalker
        {
            void GetParentElement(IUIAutomationElement el, out IUIAutomationElement parent);
            void GetFirstChildElement(IUIAutomationElement el, out IUIAutomationElement first);
            void GetLastChildElement(IUIAutomationElement el, out IUIAutomationElement last);
            void GetNextSiblingElement(IUIAutomationElement el, out IUIAutomationElement next);
            void GetPreviousSiblingElement(IUIAutomationElement el, out IUIAutomationElement prev);
        }

        [ComImport, Guid("14314595-b4bc-4055-95f2-58f2e42c9855"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IUIAutomationElementArray
        {
            int get_Length();
            void GetElement(int index, out IUIAutomationElement element);
        }

        [ComImport, Guid("d22108aa-8ac5-49a5-837b-37bbb3d7591e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IUIAutomationElement
        {
            void SetFocus();
            void GetRuntimeId();
            void FindFirst();
            void FindAll(int scope, IUIAutomationCondition condition, out IUIAutomationElementArray found);
            void FindFirstBuildCache();
            void FindAllBuildCache();
            void BuildUpdatedCache();
            void GetCurrentPropertyValue(int propertyId, out object retVal);
            void GetCurrentPropertyValueEx();
            void GetCachedPropertyValue();
            void GetCachedPropertyValueEx();
            void GetCurrentPatternAs();
            void GetCachedPatternAs();
            void GetCurrentPattern();
            void GetCachedPattern();
            void GetCachedParent();
            void GetCachedChildren();
            int get_CurrentProcessId();
            int get_CurrentControlType();
            [return: MarshalAs(UnmanagedType.BStr)]
            string get_CurrentLocalizedControlType();
            [return: MarshalAs(UnmanagedType.BStr)]
            string get_CurrentName();
            [return: MarshalAs(UnmanagedType.BStr)]
            string get_CurrentAcceleratorKey();
            [return: MarshalAs(UnmanagedType.BStr)]
            string get_CurrentAccessKey();
            int get_CurrentHasKeyboardFocus();
            int get_CurrentIsKeyboardFocusable();
            int get_CurrentIsEnabled();
            [return: MarshalAs(UnmanagedType.BStr)]
            string get_CurrentAutomationId();
            [return: MarshalAs(UnmanagedType.BStr)]
            string get_CurrentClassName();
            [return: MarshalAs(UnmanagedType.BStr)]
            string get_CurrentHelpText();
            int get_CurrentCulture();
            int get_CurrentIsControlElement();
            int get_CurrentIsContentElement();
            int get_CurrentIsPassword();
            IntPtr get_CurrentNativeWindowHandle();
            [return: MarshalAs(UnmanagedType.BStr)]
            string get_CurrentItemType();
            int get_CurrentIsOffscreen();
            int get_CurrentOrientation();
            [return: MarshalAs(UnmanagedType.BStr)]
            string get_CurrentFrameworkId();
            int get_CurrentIsRequiredForForm();
            [return: MarshalAs(UnmanagedType.BStr)]
            string get_CurrentItemStatus();
            tagRECT get_CurrentBoundingRectangle();
        }

        public static void Release(object comObj)
        {
            if (comObj != null && Marshal.IsComObject(comObj))
            {
                try
                {
                    Marshal.FinalReleaseComObject(comObj);
                }
                catch
                {
                }
            }
        }
    }
}
