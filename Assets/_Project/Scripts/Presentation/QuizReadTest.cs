using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 테스트용: 문제 CSV의 문제를 파일 순서대로 하나씩 정해진 시간 동안 퀴즈 화면에 띄운다. 헤드셋에서 글자가 잘 읽히는지 한 문제씩 보는 용도.
/// 로비에서만 돈다 (게임을 시작하면 멈춘다). 다 보면 처음부터 다시 돈다.
/// 켜는 법: <see cref="m_RunOnPlay"/>를 체크하고 Play, 또는 Play 중에 메뉴 BombDefuse > Quiz Read Test.
/// 자막에 몇 번째 문제인지, id, 글자 수를 띄운다.
/// </summary>
public class QuizReadTest : MonoBehaviour
{
    [SerializeField] GameFlowController m_Flow;
    [SerializeField] QuizBoard m_Board;
    [SerializeField, Tooltip("몇 번째 문제인지 띄울 자막. 비우면 Console에만 남긴다")] HostSubtitle m_Subtitle;
    [SerializeField, Tooltip("문제 CSV (Assets/_Project/Data/Quiz/questions.csv)")] TextAsset m_QuestionsCsv;
    [SerializeField, Tooltip("체크하면 Play하자마자 로비에서 시작한다")] bool m_RunOnPlay;
    [SerializeField, Min(0.5f), Tooltip("한 문제를 보여 주는 시간(초)")] float m_SecondsPerQuestion = 5f;
    [SerializeField, Min(1), Tooltip("처음 보여 줄 문제 번호 (파일에서 몇 번째, 1부터)")] int m_StartNumber = 1;

    Coroutine m_Routine;

    public bool IsRunning => m_Routine != null;

    void Start()
    {
        if (m_RunOnPlay)
            Begin();
    }

    void OnDisable() => End();

    /// <summary>처음(<see cref="m_StartNumber"/>)부터 돌린다. 이미 돌고 있으면 다시 시작한다.</summary>
    public void Begin()
    {
        End();
        if (m_QuestionsCsv == null || m_Board == null)
        {
            Debug.LogWarning("[QuizReadTest] 문제 CSV 또는 QuizBoard 칸이 비어 있다", this);
            return;
        }
        m_Routine = StartCoroutine(Run());
    }

    public void End()
    {
        if (m_Routine == null)
            return;
        StopCoroutine(m_Routine);
        m_Routine = null;
        if (m_Board != null)
            m_Board.Clear();
        if (m_Subtitle != null)
            m_Subtitle.Hide();
    }

    IEnumerator Run()
    {
        var questions = QuizCsvParser.Parse(m_QuestionsCsv.text, new List<string>());
        if (questions.Count == 0)
        {
            m_Routine = null;
            yield break;
        }

        var index = Mathf.Clamp(m_StartNumber - 1, 0, questions.Count - 1);
        while (true)
        {
            // 게임을 시작하면 화면을 게임에 돌려준다
            if (m_Flow != null && m_Flow.StateMachine.Current != GameState.Lobby)
            {
                m_Routine = null;
                if (m_Subtitle != null)
                    m_Subtitle.Hide();
                yield break;
            }

            var question = questions[index];
            m_Board.Show(question);
            var label = $"읽기 테스트 {index + 1}/{questions.Count} · {question.Id} · {question.Question.Length}자";
            if (m_Subtitle != null)
                m_Subtitle.Show(label, m_SecondsPerQuestion);
            Debug.Log($"[QuizReadTest] {label}: {question.Question}", this);

            // 시간 줄이 5초 동안 줄어든다 (째깍 소리는 내지 않는다)
            var start = Time.time;
            while (Time.time - start < m_SecondsPerQuestion)
            {
                if (m_Flow != null && m_Flow.StateMachine.Current != GameState.Lobby)
                    break;
                m_Board.SetRemainingTime(1f - (Time.time - start) / m_SecondsPerQuestion);
                yield return null;
            }

            index = (index + 1) % questions.Count;
        }
    }
}
