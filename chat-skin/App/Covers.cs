using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace ChatSkin
{
    /// Made-up conversations shown while the window is covered. "# title", "> me", everything else is an answer.
    class Cover
    {
        public string Title;
        public readonly List<KeyValuePair<bool, string>> Lines = new List<KeyValuePair<bool, string>>(); // true = mine

        const string Fallback = @"# 엑셀 VLOOKUP 오류 해결
> VLOOKUP에서 자꾸 #N/A 오류가 나와. 값은 분명히 있는데 왜 그럴까?
찾는 값과 표의 데이터 형식이 다르거나, 앞뒤에 공백이 있을 가능성이 큽니다.

=VLOOKUP(TRIM(A2), D:F, 3, FALSE) 처럼 TRIM으로 공백을 지워 보세요.
# 주간 일정표 정리
> 이번 주 일정을 요일별 표로 정리하려면 어떤 형식이 좋을까?
요일을 가로로, 시간대를 세로로 두는 형식이 한눈에 보기 좋습니다.
# 안내문 문장 다듬기
> 안내문이 너무 딱딱한데 부드럽게 바꾸고 싶어
명령형 대신 부탁하는 표현을 쓰고, 이유를 먼저 적으면 훨씬 부드러워집니다.";

        public static List<Cover> Load()
        {
            string text = Fallback;
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("covers.txt"))
                if (s != null) using (var r = new StreamReader(s)) text = r.ReadToEnd();
            var all = new List<Cover>();
            foreach (var raw in text.Replace("\r", "").Split('\n'))
            {
                var line = raw.Trim();
                if (line.StartsWith("# ")) { all.Add(new Cover { Title = line.Substring(2) }); continue; }
                if (line.Length == 0 || all.Count == 0) continue;
                bool mine = line.StartsWith("> ");
                all[all.Count - 1].Lines.Add(new KeyValuePair<bool, string>(mine, mine ? line.Substring(2) : line));
            }
            return all;
        }
    }
}
