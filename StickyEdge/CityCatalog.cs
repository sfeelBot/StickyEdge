using System;
using System.Collections.Generic;
using System.Linq;

namespace StickyEdge
{
    public record City(string English, string Korean, string Country, string CountryKo, string ZoneId)
    {
        public string DisplayName => $"{Korean} · {English} ({CountryKo})";
    }

    public static class ZoneEntry
    {
        private static readonly Dictionary<string, string> KnownNames = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Korea Standard Time"] = "서울",
            ["Tokyo Standard Time"] = "도쿄",
            ["Eastern Standard Time"] = "뉴욕",
            ["GMT Standard Time"] = "런던"
        };

        public static (string ZoneId, string? Label) Parse(string entry)
        {
            if (string.IsNullOrEmpty(entry)) return (entry, null);
            var split = entry.IndexOf('|');
            return split < 0 ? (entry, null) : (entry[..split], entry[(split + 1)..]);
        }
        public static string Format(string zoneId, string? label) => string.IsNullOrEmpty(label) ? zoneId : zoneId + "|" + label;

        public static (string ZoneId, string? Label) Key(string entry)
        {
            var (zoneId, label) = Parse(entry);
            if (string.IsNullOrEmpty(zoneId)) return ("", null);
            return (zoneId.ToUpperInvariant(),
                string.IsNullOrEmpty(label) ? KnownNames.GetValueOrDefault(zoneId) : label);
        }
    }

    public static class CityCatalog
    {
        private static City C(string e, string k, string c, string ck, string z) => new(e, k, c, ck, z);
        private static readonly City[] Cities =
        {
            C("Seoul", "서울", "South Korea", "대한민국", "Korea Standard Time"), C("Tokyo", "도쿄", "Japan", "일본", "Tokyo Standard Time"), C("Beijing", "베이징", "China", "중국", "China Standard Time"), C("Shanghai", "상하이", "China", "중국", "China Standard Time"), C("Hong Kong", "홍콩", "Hong Kong", "홍콩", "China Standard Time"), C("Taipei", "타이베이", "Taiwan", "대만", "Taipei Standard Time"), C("Singapore", "싱가포르", "Singapore", "싱가포르", "Singapore Standard Time"), C("Kuala Lumpur", "쿠알라룸푸르", "Malaysia", "말레이시아", "Singapore Standard Time"), C("Bangkok", "방콕", "Thailand", "태국", "SE Asia Standard Time"), C("Hanoi", "하노이", "Vietnam", "베트남", "SE Asia Standard Time"), C("Jakarta", "자카르타", "Indonesia", "인도네시아", "SE Asia Standard Time"), C("Manila", "마닐라", "Philippines", "필리핀", "Singapore Standard Time"), C("New Delhi", "뉴델리", "India", "인도", "India Standard Time"), C("Dubai", "두바이", "United Arab Emirates", "아랍에미리트", "Arabian Standard Time"), C("Istanbul", "이스탄불", "Turkey", "튀르키예", "Turkey Standard Time"), C("Moscow", "모스크바", "Russia", "러시아", "Russian Standard Time"), C("Cairo", "카이로", "Egypt", "이집트", "Egypt Standard Time"), C("Johannesburg", "요하네스버그", "South Africa", "남아프리카공화국", "South Africa Standard Time"),
            C("London", "런던", "United Kingdom", "영국", "GMT Standard Time"), C("Paris", "파리", "France", "프랑스", "Romance Standard Time"), C("Berlin", "베를린", "Germany", "독일", "W. Europe Standard Time"), C("Rome", "로마", "Italy", "이탈리아", "W. Europe Standard Time"), C("Madrid", "마드리드", "Spain", "스페인", "Romance Standard Time"), C("Amsterdam", "암스테르담", "Netherlands", "네덜란드", "W. Europe Standard Time"), C("Zurich", "취리히", "Switzerland", "스위스", "W. Europe Standard Time"), C("Vienna", "빈", "Austria", "오스트리아", "W. Europe Standard Time"), C("Prague", "프라하", "Czechia", "체코", "Central Europe Standard Time"), C("Warsaw", "바르샤바", "Poland", "폴란드", "Central European Standard Time"), C("Budapest", "부다페스트", "Hungary", "헝가리", "Central Europe Standard Time"), C("Athens", "아테네", "Greece", "그리스", "GTB Standard Time"), C("Helsinki", "헬싱키", "Finland", "핀란드", "FLE Standard Time"), C("Stockholm", "스톡홀름", "Sweden", "스웨덴", "W. Europe Standard Time"), C("Oslo", "오슬로", "Norway", "노르웨이", "W. Europe Standard Time"), C("Copenhagen", "코펜하겐", "Denmark", "덴마크", "Romance Standard Time"), C("Lisbon", "리스본", "Portugal", "포르투갈", "GMT Standard Time"), C("Dublin", "더블린", "Ireland", "아일랜드", "GMT Standard Time"), C("Kyiv", "키이우", "Ukraine", "우크라이나", "FLE Standard Time"),
            C("Sydney", "시드니", "Australia", "호주", "AUS Eastern Standard Time"), C("Melbourne", "멜버른", "Australia", "호주", "AUS Eastern Standard Time"), C("Perth", "퍼스", "Australia", "호주", "W. Australia Standard Time"), C("Auckland", "오클랜드", "New Zealand", "뉴질랜드", "New Zealand Standard Time"), C("Honolulu", "호놀룰루", "United States", "미국", "Hawaiian Standard Time"), C("Anchorage", "앵커리지", "United States", "미국", "Alaskan Standard Time"), C("Los Angeles", "로스앤젤레스", "United States", "미국", "Pacific Standard Time"), C("Denver", "덴버", "United States", "미국", "Mountain Standard Time"), C("Chicago", "시카고", "United States", "미국", "Central Standard Time"), C("New York", "뉴욕", "United States", "미국", "Eastern Standard Time"), C("Toronto", "토론토", "Canada", "캐나다", "Eastern Standard Time"), C("Vancouver", "밴쿠버", "Canada", "캐나다", "Pacific Standard Time"), C("Mexico City", "멕시코시티", "Mexico", "멕시코", "Central Standard Time (Mexico)"), C("Bogota", "보고타", "Colombia", "콜롬비아", "SA Pacific Standard Time"), C("Lima", "리마", "Peru", "페루", "SA Pacific Standard Time"), C("Santiago", "산티아고", "Chile", "칠레", "Pacific SA Standard Time"), C("Buenos Aires", "부에노스아이레스", "Argentina", "아르헨티나", "Argentina Standard Time"), C("Sao Paulo", "상파울루", "Brazil", "브라질", "E. South America Standard Time"),
            C("San Francisco", "샌프란시스코", "United States", "미국", "Pacific Standard Time"),
            C("Seattle", "시애틀", "United States", "미국", "Pacific Standard Time"),
            C("Washington D.C.", "워싱턴 D.C.", "United States", "미국", "Eastern Standard Time"),
            C("Boston", "보스턴", "United States", "미국", "Eastern Standard Time"),
            C("Osaka", "오사카", "Japan", "일본", "Tokyo Standard Time"),
            C("Ho Chi Minh City", "호치민", "Vietnam", "베트남", "SE Asia Standard Time"),
            C("Mumbai", "뭄바이", "India", "인도", "India Standard Time"),
            C("Shenzhen", "선전", "China", "중국", "China Standard Time"),
            C("Frankfurt", "프랑크푸르트", "Germany", "독일", "W. Europe Standard Time"),
            C("Munich", "뮌헨", "Germany", "독일", "W. Europe Standard Time"),
            C("Milan", "밀라노", "Italy", "이탈리아", "W. Europe Standard Time"),
            C("Barcelona", "바르셀로나", "Spain", "스페인", "Romance Standard Time"),
            C("Brussels", "브뤼셀", "Belgium", "벨기에", "Romance Standard Time"),
            C("Geneva", "제네바", "Switzerland", "스위스", "W. Europe Standard Time")
        };
        public static IReadOnlyList<City> All { get; } = Cities;
        public static IReadOnlyList<City> Search(string? query)
        {
            string normalized = WithoutSpaces(query ?? "");
            if (normalized.Length == 0) return All;
            return Cities.Where(c => Matches(c.English, normalized) || Matches(c.Korean, normalized) ||
                Matches(c.Country, normalized) || Matches(c.CountryKo, normalized)).ToList();
        }

        internal static string WithoutSpaces(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));
        internal static bool Matches(string text, string normalizedQuery) =>
            WithoutSpaces(text).Contains(normalizedQuery, StringComparison.OrdinalIgnoreCase);
    }
}
