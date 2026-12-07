using UnityEditor;
using UnityEngine;

namespace LuanShi
{
    /// <summary>Dropdown of the three demo matches (labelled), plus the raw run id underneath for any other run.</summary>
    [CustomPropertyDrawer(typeof(ReplayRunPickerAttribute))]
    public sealed class ReplayRunPickerDrawer : PropertyDrawer
    {
        static readonly string[] Labels =
        {
            "Short win, loop on  (5 seasons, Wei breaks the pact and wins)",
            "Long match, stopped at 21 seasons  (Wancheng capture and counterattack)",
            "Longer win, loop on  (Shu breaks the alliance, Wei wins in season 24)",
            "Other (type a run id below)",
        };
        static readonly string[] Ids =
        {
            "run-20261130155425779-38a4f5e9",
            "run-20261130110359342-a61cc2b4",
            "run-20261130164803769-ddfb40e2",
        };

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
            => EditorGUIUtility.singleLineHeight * 2f + EditorGUIUtility.standardVerticalSpacing;

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (property.propertyType != SerializedPropertyType.String)
            {
                EditorGUI.PropertyField(position, property, label);
                return;
            }

            float line = EditorGUIUtility.singleLineHeight;
            var top = new Rect(position.x, position.y, position.width, line);
            var bottom = new Rect(position.x, position.y + line + EditorGUIUtility.standardVerticalSpacing, position.width, line);

            int current = System.Array.IndexOf(Ids, property.stringValue);
            if (current < 0) current = Ids.Length;
            int picked = EditorGUI.Popup(top, label.text, current, Labels);
            if (picked != current && picked < Ids.Length) property.stringValue = Ids[picked];
            property.stringValue = EditorGUI.TextField(bottom, " ", property.stringValue);
        }
    }
}
