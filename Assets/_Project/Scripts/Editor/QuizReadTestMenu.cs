using UnityEditor;
using UnityEngine;

/// <summary>Play 중에 문제 읽기 테스트(<see cref="QuizReadTest"/>)를 켜고 끈다.</summary>
static class QuizReadTestMenu
{
    const string k_Menu = "BombDefuse/Quiz Read Test";

    [MenuItem(k_Menu)]
    static void Toggle()
    {
        var test = Object.FindAnyObjectByType<QuizReadTest>();
        if (test == null)
        {
            Debug.LogWarning("[QuizReadTest] 씬에 QuizReadTest가 없다 (GameFlow 오브젝트에 붙인다)");
            return;
        }

        if (test.IsRunning)
            test.End();
        else
            test.Begin();
    }

    [MenuItem(k_Menu, true)]
    static bool CanToggle()
    {
        Menu.SetChecked(k_Menu, Application.isPlaying && Object.FindAnyObjectByType<QuizReadTest>() is { IsRunning: true });
        return Application.isPlaying;
    }
}
