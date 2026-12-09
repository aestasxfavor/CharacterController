#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

/// <summary>
/// CameraProfile 인스펙터의 항목 이름을 한글로 보여준다.
/// 반드시 프로젝트의 "Editor" 폴더 안에 둘 것. (CameraProfile.cs는 수정하지 않는다)
/// </summary>
[CustomEditor(typeof(CameraProfile))]
public class CameraProfileEditor : Editor
{
    private static readonly (string field, string label)[] Rows =
    {
        ("verticalFov",    "시야각 FOV (도)"),
        ("distance",       "거리 (m)"),
        ("pivotHeight",    "추적점 높이 (m)"),
        ("shoulderOffset", "어깨 오프셋 (m, 좌우 치우침)"),
        ("roll",           "롤 (도, 화면 기울기)"),
        ("pitchOffset",   "시선 들기 (도, +면 위를 봄)"),
        ("rollPeakTime",   "롤 최대 유지 시간 (초, 0이면 펄스 끔)"),
        ("rollSettleRatio","롤 풀린 뒤 비율 (0~1)"),
        ("rollSettleTime", "롤 풀리는 시간 (초)"),
        ("transitionIn",   "진입 시간 (초)"),
        ("transitionOut",  "복귀 시간 (초)"),
    };

    public override void OnInspectorGUI()
    {
        serializedObject.Update();

        // Tooltip, Min 속성은 PropertyField가 그대로 적용한다. 라벨만 바꾼다.
        foreach (var row in Rows)
        {
            SerializedProperty prop = serializedObject.FindProperty(row.field);
            if (prop != null)
                EditorGUILayout.PropertyField(prop, new GUIContent(row.label, prop.tooltip));
        }

        serializedObject.ApplyModifiedProperties();
    }
}
#endif