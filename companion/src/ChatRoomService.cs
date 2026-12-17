using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace ExilePulse
{
    public class ChatMessage
    {
        public long id { get; set; }
        public string channel { get; set; }
        public string nickname { get; set; }
        public string classTag { get; set; }
        public string text { get; set; }
        public string sentAt { get; set; }
        public long createdAtMs { get; set; }
        public bool scamWarning { get; set; }
        public string sharedItemName { get; set; }
        public string sharedItemPrice { get; set; }
        public string sharedItemRaw { get; set; }
        public bool isSystem { get; set; }
    }

    public class ChatRoomService
    {
        private static readonly Regex RiskKeywordRx = new Regex(
            @"(?:버스|선불|대리|계좌|현금|카톡|오픈채팅|carry|bus|rmt|선입금)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex ReservedNickRx = new Regex(
            @"(?:시스템|관리자|운영자|개발자|어드민|공지|system|admin|moderator|\bgm\b|staff|official)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex BlockedUrlRx = new Regex(
            @"(?:https?://|www\.|discord\.gg|open\.kakao\.com|bit\.ly|tinyurl\.com|t\.me/)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private readonly object _sync = new object();
        private readonly List<ChatMessage> _messages = new List<ChatMessage>();
        private readonly Dictionary<string, DateTime> _onlineClients = new Dictionary<string, DateTime>();
        private readonly Dictionary<string, DateTime> _lastSentByClient = new Dictionary<string, DateTime>();
        private int _nextId = 1;

        public event Action<ChatMessage> MessageAdded;

        public ChatRoomService()
        {
            SeedWelcomeMessages();
        }

        private void SeedWelcomeMessages()
        {
            AddInternal(new ChatMessage
            {
                channel = "general",
                nickname = "시스템",
                classTag = "안내",
                text = "유배자 자유 수다방에 오신 것을 환영합니다! 여기서 버스·대리·거래 구인 시 발생하는 사기 피해는 일절 보장하지 않습니다.",
                sentAt = DateTime.Now.ToString("HH:mm"),
                isSystem = true
            });
            AddInternal(new ChatMessage
            {
                channel = "price",
                nickname = "시스템",
                classTag = "안내",
                text = "시세 질문 채널입니다. 하단의 [⚔ 아이템 공유] 버튼으로 분석 중인 장비를 바로 공유해 물어보세요.",
                sentAt = DateTime.Now.ToString("HH:mm"),
                isSystem = true
            });
            AddInternal(new ChatMessage
            {
                channel = "build",
                nickname = "시스템",
                classTag = "안내",
                text = "액트 동선·전직 시험·빌드 팁을 자유롭게 나누는 채널입니다. (버스 구인 사기 주의!)",
                sentAt = DateTime.Now.ToString("HH:mm"),
                isSystem = true
            });
        }

        private void AddInternal(ChatMessage msg)
        {
            msg.id = _nextId++;
            _messages.Add(msg);
            if (_messages.Count > 250)
            {
                _messages.RemoveAt(0);
            }
        }

        public int TouchPresence(string clientId)
        {
            lock (_sync)
            {
                DateTime now = DateTime.UtcNow;
                if (!string.IsNullOrWhiteSpace(clientId))
                {
                    _onlineClients[clientId.Trim()] = now;
                }
                List<string> expired = new List<string>();
                foreach (KeyValuePair<string, DateTime> kv in _onlineClients)
                {
                    if ((now - kv.Value).TotalSeconds > 35)
                        expired.Add(kv.Key);
                }
                foreach (string k in expired) _onlineClients.Remove(k);
                return Math.Max(1, _onlineClients.Count);
            }
        }

        public List<ChatMessage> GetMessages(string channel)
        {
            string ch = NormalizeChannel(channel);
            long cutoff = ToUnixMs(DateTime.UtcNow) - (60L * 60L * 1000L);
            lock (_sync)
            {
                _messages.RemoveAll(delegate(ChatMessage m) { return !m.isSystem && m.createdAtMs > 0 && m.createdAtMs < cutoff; });
                List<ChatMessage> list = new List<ChatMessage>();
                foreach (ChatMessage m in _messages)
                {
                    if (m.channel == ch) list.Add(m);
                }
                return list;
            }
        }

        private static long ToUnixMs(DateTime utc)
        {
            return (long)(utc - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
        }

        public ChatMessage PostMessage(
            string channel,
            string clientId,
            string nickname,
            string classTag,
            string text,
            string sharedItemName,
            string sharedItemPrice,
            string sharedItemRaw,
            out string error)
        {
            error = null;
            string ch = NormalizeChannel(channel);
            string cleanText = (text ?? "").Trim();
            if (cleanText.Length == 0 && string.IsNullOrWhiteSpace(sharedItemName))
            {
                error = "메시지를 입력해 주세요.";
                return null;
            }
            if (cleanText.Length > 220) cleanText = cleanText.Substring(0, 220);

            string cleanNick = string.IsNullOrWhiteSpace(nickname) ? "유배자" : nickname.Trim();
            if (cleanNick.Length > 18) cleanNick = cleanNick.Substring(0, 18);
            if (ReservedNickRx.IsMatch(cleanNick))
            {
                error = "사칭 방지를 위해 사용할 수 없는 닉네임입니다 (시스템/관리자/운영자 등).";
                return null;
            }
            if (BlockedUrlRx.IsMatch(cleanText))
            {
                error = "피싱·사기 예방을 위해 외부 링크(URL/오픈채팅/디스코드 초대)는 입력할 수 없습니다.";
                return null;
            }

            string cleanClass = (classTag ?? "").Trim();
            if (cleanClass.Length > 10) cleanClass = cleanClass.Substring(0, 10);

            string cid = string.IsNullOrWhiteSpace(clientId) ? cleanNick : clientId.Trim();

            ChatMessage created;
            lock (_sync)
            {
                DateTime now = DateTime.UtcNow;
                DateTime prev;
                if (_lastSentByClient.TryGetValue(cid, out prev) && (now - prev).TotalMilliseconds < 900)
                {
                    error = "도배 방지를 위해 잠시 후 다시 입력해 주세요.";
                    return null;
                }
                _lastSentByClient[cid] = now;
                _onlineClients[cid] = now;

                created = new ChatMessage();
                created.channel = ch;
                created.nickname = cleanNick;
                created.classTag = cleanClass;
                created.text = cleanText;
                created.sentAt = DateTime.Now.ToString("HH:mm");
                created.createdAtMs = ToUnixMs(DateTime.UtcNow);
                created.scamWarning = RiskKeywordRx.IsMatch(cleanText);
                created.sharedItemName = sharedItemName ?? "";
                created.sharedItemPrice = sharedItemPrice ?? "";
                created.sharedItemRaw = sharedItemRaw ?? "";
                created.isSystem = false;

                AddInternal(created);
            }

            Action<ChatMessage> handler = MessageAdded;
            if (handler != null) handler(created);
            return created;
        }

        private static string NormalizeChannel(string channel)
        {
            string c = (channel ?? "general").Trim().ToLowerInvariant();
            if (c == "price" || c == "build") return c;
            return "general";
        }
    }
}
