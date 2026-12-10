using System;
using System.Collections.Generic;

namespace CupheadCoop
{
    public enum CoopLang
    {
        English = 0,
        French = 1,
        Italian = 2,
        German = 3,
        SpanishSpain = 4,
        SpanishAmerica = 5,
        Korean = 6,
        Russian = 7,
        Polish = 8,
        PortugueseBrazil = 9,
        Japanese = 10,
        SimplifiedChinese = 11
    }

    /// <summary>
    /// Full 12-language localization table matching every official Cuphead Steam language.
    /// Automatically follows Cuphead's Localization.language unless overridden in doorstop_config.ini.
    /// </summary>
    public static class CoopLocalization
    {
        private static readonly Dictionary<string, string[]> Table = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            // Order: 0=EN, 1=FR, 2=IT, 3=DE, 4=ES(ES), 5=ES(LA), 6=KO, 7=RU, 8=PL, 9=PT-BR, 10=JA, 11=ZH-CN
            { "menu_item", new string[] {
                "ONLINE CO-OP", "CO-OP EN LIGNE", "CO-OP ONLINE", "ONLINE-KOOP",
                "CO-OP EN LINEA", "CO-OP EN LINEA", "온라인 협동", "ОНЛАЙН КООП",
                "KOOPERACJA ONLINE", "CO-OP ONLINE", "オンライン協力", "在线合作"
            }},
            { "menu_item_on", new string[] {
                "ONLINE CO-OP (ON)", "CO-OP EN LIGNE (ON)", "CO-OP ONLINE (ON)", "ONLINE-KOOP (AN)",
                "CO-OP EN LINEA (ON)", "CO-OP EN LINEA (ON)", "온라인 협동 (ON)", "ОНЛАЙН КООП (ВКЛ)",
                "KOOPERACJA ONLINE (ON)", "CO-OP ONLINE (ON)", "オンライン協力 (ON)", "在线合作 (已连)"
            }},
            { "host_steam", new string[] {
                "HOST STEAM LOBBY", "CREER UN SALON STEAM", "CREA STANZA STEAM", "STEAM-LOBBY ERSTELLEN",
                "CREAR SALA STEAM", "CREAR SALA STEAM", "STEAM 로비 만들기", "СОЗДАТЬ ЛОББИ STEAM",
                "UTWORZ LOBBY STEAM", "CRIAR SALA STEAM", "STEAMロビー作成", "创建STEAM房间"
            }},
            { "join_code", new string[] {
                "JOIN WITH CODE", "REJOINDRE PAR CODE", "UNISCITI CON CODICE", "MIT CODE BEITRETEN",
                "UNIRSE CON CODIGO", "UNIRSE CON CODIGO", "코드로 참가", "ВОЙТИ ПО КОДУ",
                "DOLACZ Z KODEM", "ENTRAR COM CODIGO", "コードで参加", "输入代码加入"
            }},
            { "friends_hosting", new string[] {
                "FRIENDS HOSTING ({0})", "AMIS EN LIGNE ({0})", "AMICI ONLINE ({0})", "FREUNDE ONLINE ({0})",
                "AMIGOS JUGANDO ({0})", "AMIGOS JUGANDO ({0})", "플레이 중인 친구 ({0})", "ДРУЗЬЯ В ИГРЕ ({0})",
                "ZNAJOMI W GRZE ({0})", "AMIGOS JOGANDO ({0})", "フレンド募集中 ({0})", "好友房间 ({0})"
            }},
            { "join_friend", new string[] {
                "JOIN: {0}", "REJOINDRE: {0}", "UNISCITI: {0}", "BEITRETEN: {0}",
                "UNIRSE: {0}", "UNIRSE: {0}", "참가: {0}", "ВОЙТИ: {0}",
                "DOLACZ: {0}", "ENTRAR: {0}", "参加: {0}", "加入: {0}"
            }},
            { "select_save", new string[] {
                "SELECT SAVE", "CHOISIR SAUVEGARDE", "SELEZIONA SALVATAGGIO", "SPIELSTAND WAHLEN",
                "SELECCIONAR PARTIDA", "SELECCIONAR PARTIDA", "저장 슬롯 선택", "ВЫБРАТЬ СОХРАНЕНИЕ",
                "WYBIERZ ZAPIS", "SELECIONAR SAVE", "セーブ選択", "选择存档"
            }},
            { "invite_steam", new string[] {
                "INVITE ON STEAM", "INVITER SUR STEAM", "INVITA SU STEAM", "AUF STEAM EINLADEN",
                "INVITAR EN STEAM", "INVITAR EN STEAM", "STEAM 친구 초대", "ПРИГЛАСИТЬ В STEAM",
                "ZAPROS NA STEAM", "CONVIDAR NA STEAM", "STEAMで招待", "在STEAM邀请好友"
            }},
            { "copy_code", new string[] {
                "COPY CODE", "COPIER LE CODE", "COPIA CODICE", "CODE KOPIEREN",
                "COPIAR CODIGO", "COPIAR CODIGO", "코드 복사", "КОПИРОВАТЬ КОД",
                "KOPIUJ KOD", "COPIAR CODIGO", "コードをコピー", "复制房间代码"
            }},
            { "disconnect", new string[] {
                "DISCONNECT", "DECONNECTER", "DISCONNETTI", "TRENNEN",
                "DESCONECTAR", "DESCONECTAR", "연결 끊기", "ОТКЛЮЧИТЬСЯ",
                "ROZLACZ", "DESCONECTAR", "切断する", "断开连接"
            }},
            { "back", new string[] {
                "BACK", "RETOUR", "INDIETRO", "ZURUCK",
                "VOLVER", "VOLVER", "뒤로", "НАЗАД",
                "WSTECZ", "VOLTAR", "戻る", "返回"
            }},
            { "waiting_partner", new string[] {
                "WAITING FOR PARTNER...", "EN ATTENTE D'UN AMI...", "IN ATTESA DEL PARTNER...", "WARTE AUF PARTNER...",
                "ESPERANDO COMPANERO...", "ESPERANDO COMPANERO...", "파트너 대기 중...", "ОЖИДАНИЕ ПАРТНЕРА...",
                "OCZEKIWANIE NA GRACZA...", "AGUARDANDO PARCEIRO...", "パートナー待機中...", "等待好友加入..."
            }},
            { "connected_partner", new string[] {
                "CONNECTED: {0} ({1:F0} MS)", "CONNECTE: {0} ({1:F0} MS)", "CONNESSO: {0} ({1:F0} MS)", "VERBUNDEN: {0} ({1:F0} MS)",
                "CONECTADO: {0} ({1:F0} MS)", "CONECTADO: {0} ({1:F0} MS)", "연결됨: {0} ({1:F0} MS)", "ПОДКЛЮЧЕНО: {0} ({1:F0} MS)",
                "POLACZONO: {0} ({1:F0} MS)", "CONECTADO: {0} ({1:F0} MS)", "接続中: {0} ({1:F0} MS)", "已连接: {0} ({1:F0} MS)"
            }},
            { "code_prefix", new string[] {
                "CODE: {0}", "CODE: {0}", "CODICE: {0}", "CODE: {0}",
                "CODIGO: {0}", "CODIGO: {0}", "코드: {0}", "КОД: {0}",
                "KOD: {0}", "CODIGO: {0}", "コード: {0}", "代码: {0}"
            }},
            { "steam_offline", new string[] {
                "STEAM OFFLINE (USE {0} FOR UDP)", "STEAM HORS LIGNE ({0} POUR UDP)", "STEAM OFFLINE (USA {0} PER UDP)", "STEAM OFFLINE ({0} FUR UDP)",
                "STEAM DESCONECTADO ({0} PARA UDP)", "STEAM DESCONECTADO ({0} PARA UDP)", "STEAM 오프라인 (UDP: {0})", "STEAM НЕ В СЕТИ (UDP: {0})",
                "STEAM OFFLINE (UDP: {0})", "STEAM OFFLINE (USE {0} PARA UDP)", "STEAMオフライン (UDP: {0})", "STEAM离线 (按{0}用UDP)"
            }},
            { "footer_hint", new string[] {
                "{0}: TECHNICAL / UDP PANEL    v{1}", "{0}: PANNEAU TECHNIQUE / UDP    v{1}", "{0}: PANNELLO TECNICO / UDP    v{1}", "{0}: TECHNIK- / UDP-MENUE    v{1}",
                "{0}: PANEL TECNICO / UDP    v{1}", "{0}: PANEL TECNICO / UDP    v{1}", "{0}: 기술 / UDP 패널    v{1}", "{0}: ТЕХ. ПАНЕЛЬ / UDP    v{1}",
                "{0}: PANEL TECHNICZNY / UDP    v{1}", "{0}: PAINEL TECNICO / UDP    v{1}", "{0}: 詳細 / UDPパネル    v{1}", "{0}: 高级 / UDP面板    v{1}"
            }},
            { "fb_creating", new string[] {
                "CREATING STEAM LOBBY...", "CREATION DU SALON...", "CREAZIONE STANZA...", "ERSTELLE LOBBY...",
                "CREANDO SALA STEAM...", "CREANDO SALA STEAM...", "로비 생성 중...", "СОЗДАНИЕ ЛОББИ...",
                "TWORZENIE LOBBY...", "CRIANDO SALA STEAM...", "ロビー作成中...", "正在创建房间..."
            }},
            { "fb_joining", new string[] {
                "JOINING LOBBY...", "CONNEXION AU SALON...", "ACCESSO ALLA STANZA...", "TRETE LOBBY BEI...",
                "UNIENDOSE A LA SALA...", "UNIENDOSE A LA SALA...", "로비 참가 중...", "ВХОД В ЛОББИ...",
                "DOLACZANIE...", "ENTRANDO NA SALA...", "ロビー参加中...", "正在加入房间..."
            }},
            { "fb_copy_first", new string[] {
                "COPY A VALID CODE FIRST", "COPIEZ UN CODE VALIDE", "COPIA PRIMA UN CODICE VALIDO", "ZUERST GULTIGEN CODE KOPIEREN",
                "COPIA UN CODIGO VALIDO PRIMERO", "COPIA UN CODIGO VALIDO PRIMERO", "먼저 유효한 코드를 복사하세요", "СНАЧАЛА СКОПИРУЙТЕ КОД",
                "NAJPIERW SKOPIUJ KOD", "COPIE UM CODIGO VALIDO PRIMEIRO", "有効なコードをコピーしてください", "请先复制有效的房间代码"
            }},
            { "fb_invite_opened", new string[] {
                "STEAM INVITE OPENED", "INVITATION STEAM OUVERTE", "INVITO STEAM APERTO", "STEAM-EINLADUNG GEOFFNET",
                "INVITACION DE STEAM ABIERTA", "INVITACION DE STEAM ABIERTA", "STEAM 초대 창 열림", "ПРИГЛАШЕНИЕ STEAM ОТКРЫТО",
                "OTWARTO ZAPROSZENIE STEAM", "CONVITE STEAM ABERTO", "STEAM招待を開きました", "已打开STEAM邀请窗口"
            }},
            { "fb_waiting_lobby", new string[] {
                "WAITING FOR STEAM LOBBY...", "EN ATTENTE DU SALON...", "IN ATTESA DELLA STANZA...", "WARTE AUF STEAM-LOBBY...",
                "ESPERANDO SALA STEAM...", "ESPERANDO SALA STEAM...", "STEAM 로비 대기 중...", "ОЖИДАНИЕ ЛОББИ STEAM...",
                "OCZEKIWANIE NA LOBBY...", "AGUARDANDO SALA STEAM...", "ロビー準備中...", "正在等待STEAM房间..."
            }},
            { "fb_code_copied", new string[] {
                "CODE COPIED!", "CODE COPIE !", "CODICE COPIATO!", "CODE KOPIERT!",
                "CODIGO COPIADO!", "CODIGO COPIADO!", "코드가 복사되었습니다!", "КОД СКОПИРОВАН!",
                "KOD SKOPIOWANY!", "CODIGO COPIADO!", "コードをコピーしました！", "代码已复制！"
            }},
            { "fb_no_code", new string[] {
                "NO ACTIVE CODE", "AUCUN CODE ACTIF", "NESSUN CODICE ATTIVO", "KEIN AKTIVER CODE",
                "SIN CODIGO ACTIVO", "SIN CODIGO ACTIVO", "활성 코드 없음", "НЕТ АКТИВНОГО КОДА",
                "BRAK AKTYWNEGO KODU", "SEM CODIGO ATIVO", "コードがありません", "没有活跃代码"
            }},
            { "fb_disconnected", new string[] {
                "SESSION DISCONNECTED", "SESSION DECONNECTEE", "SESSIONE DISCONNESSA", "SITZUNG GETRENNT",
                "SESION DESCONECTADA", "SESION DESCONECTADA", "연결이 끊어졌습니다", "СЕССИЯ ОТКЛЮЧЕНА",
                "ROZLACZONO SESJE", "SESSAO DESCONECTADA", "セッションを切断しました", "已断开会话"
            }}
        };

        public static CoopLang GetActiveLanguage()
        {
            string cfgLang = CoopConfig.Language;
            if (!string.IsNullOrEmpty(cfgLang) && !string.Equals(cfgLang, "auto", StringComparison.OrdinalIgnoreCase))
            {
                CoopLang forced;
                if (TryParseLanguageCode(cfgLang, out forced))
                    return forced;
            }

            try
            {
                int gameLang = (int)Localization.language;
                if (gameLang >= 0 && gameLang <= 11)
                    return (CoopLang)gameLang;
            }
            catch { }

            return CoopLang.English;
        }

        public static bool TryParseLanguageCode(string code, out CoopLang lang)
        {
            lang = CoopLang.English;
            if (string.IsNullOrEmpty(code))
                return false;

            string c = code.Trim().ToLowerInvariant();
            switch (c)
            {
                case "en":
                case "en-us":
                    lang = CoopLang.English; return true;
                case "fr":
                case "fr-fr":
                    lang = CoopLang.French; return true;
                case "it":
                case "it-it":
                    lang = CoopLang.Italian; return true;
                case "de":
                case "de-de":
                    lang = CoopLang.German; return true;
                case "es":
                case "es-es":
                    lang = CoopLang.SpanishSpain; return true;
                case "es-la":
                case "es-419":
                case "es-mx":
                    lang = CoopLang.SpanishAmerica; return true;
                case "ko":
                case "ko-kr":
                    lang = CoopLang.Korean; return true;
                case "ru":
                case "ru-ru":
                    lang = CoopLang.Russian; return true;
                case "pl":
                case "pl-pl":
                    lang = CoopLang.Polish; return true;
                case "pt":
                case "pt-br":
                    lang = CoopLang.PortugueseBrazil; return true;
                case "ja":
                case "jp":
                case "ja-jp":
                    lang = CoopLang.Japanese; return true;
                case "zh":
                case "zh-cn":
                case "zh-hans":
                    lang = CoopLang.SimplifiedChinese; return true;
                default:
                    return false;
            }
        }

        public static string Get(string key)
        {
            string[] arr;
            if (!Table.TryGetValue(key, out arr) || arr == null || arr.Length == 0)
                return key;

            int idx = (int)GetActiveLanguage();
            if (idx < 0 || idx >= arr.Length)
                idx = 0;
            return arr[idx] ?? arr[0];
        }

        public static string Format(string key, object arg0)
        {
            return string.Format(Get(key), arg0);
        }

        public static string Format(string key, object arg0, object arg1)
        {
            return string.Format(Get(key), arg0, arg1);
        }
    }
}
