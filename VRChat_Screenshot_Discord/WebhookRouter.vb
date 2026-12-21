Imports System.IO
Imports System.Text.RegularExpressions
Imports Newtonsoft.Json
Imports Newtonsoft.Json.Linq

''' <summary>
''' VRChat インスタンス種別 (hub467: Webhook 自動振り分け用)。
''' VRChat のロケーション文字列 (wrld_...:instanceId~...) のタグから判定する。
'''   - タグ無し            : Public
'''   - ~hidden(usr_...)    : Friends+ (フレンドのフレンドまで参加可)
'''   - ~friends(usr_...)   : Friends (フレンドのみ)
'''   - ~private(usr_...)   : Invite (招待のみ)。~canRequestInvite が付くと Invite+
'''   - ~group(grp_...)     : Group。~groupAccessType(public|plus) で種別が分かれる
''' </summary>
Public Enum VrChatInstanceType
    Unknown = 0
    [Public] = 1
    FriendsPlus = 2
    Friends = 3
    InvitePlus = 4
    Invite = 5
    GroupPublic = 6
    GroupPlus = 7
    Group = 8
End Enum

''' <summary>
''' 1枚の撮影に対するルーティング文脈 (ワールド名・ロケーション・
''' インスタンス種別)。撮影時点で確定させ、遅延送信・再送でもこの文脈で
''' 送信先を選ぶ (送信時点の現在地で選ばない)。
''' </summary>
Public Class RoutingContext
    Public Property WorldName As String = String.Empty
    Public Property LocationString As String = String.Empty
    Public Property InstanceType As VrChatInstanceType = VrChatInstanceType.Unknown
End Class

''' <summary>
''' VRChat ログ (output_log) のテキストからワールド名とインスタンス種別を
''' 取り出す純粋関数群 (hub467)。ファイル IO は呼び出し側が行う。
''' </summary>
Public Module VrChatLogParser

    ''' <summary>最後の "Entering Room:" 行からワールド名を得る。無ければ空文字。</summary>
    Public Function ExtractWorldName(logText As String) As String
        If String.IsNullOrEmpty(logText) Then Return String.Empty
        Dim found As String = String.Empty
        For Each line In logText.Split({vbCrLf, vbLf}, StringSplitOptions.None)
            If line.Contains("Entering Room:") Then
                Dim match = Regex.Match(line, "Entering Room: (.+)")
                If match.Success Then found = match.Groups(1).Value.Trim()
            End If
        Next
        Return found
    End Function

    ''' <summary>
    ''' 最後の "Joining wrld_..." 行からロケーション文字列全体
    ''' (wrld_...:instanceId~tag...) を得る。無ければ空文字。
    ''' </summary>
    Public Function ExtractLocationString(logText As String) As String
        If String.IsNullOrEmpty(logText) Then Return String.Empty
        Dim found As String = String.Empty
        For Each line In logText.Split({vbCrLf, vbLf}, StringSplitOptions.None)
            Dim match = Regex.Match(line, "Joining (wrld_[^\s]+)")
            If match.Success Then found = match.Groups(1).Value.Trim()
        Next
        Return found
    End Function

    ''' <summary>ロケーション文字列 (またはインスタンス部分のみ) から種別を判定する。</summary>
    Public Function ParseInstanceType(locationOrInstance As String) As VrChatInstanceType
        If String.IsNullOrEmpty(locationOrInstance) Then Return VrChatInstanceType.Unknown
        Dim value As String = locationOrInstance
        If value.Contains("~hidden(") Then Return VrChatInstanceType.FriendsPlus
        If value.Contains("~friends(") Then Return VrChatInstanceType.Friends
        If value.Contains("~group(") Then
            If value.Contains("~groupAccessType(public)") Then Return VrChatInstanceType.GroupPublic
            If value.Contains("~groupAccessType(plus)") Then Return VrChatInstanceType.GroupPlus
            Return VrChatInstanceType.Group
        End If
        If value.Contains("~private(") Then
            If value.Contains("~canRequestInvite") Then Return VrChatInstanceType.InvitePlus
            Return VrChatInstanceType.Invite
        End If
        ' タグが無く、ワールドID:インスタンスID の形があれば Public
        If value.Contains(":") OrElse value.StartsWith("wrld_") Then
            Return VrChatInstanceType.Public
        End If
        Return VrChatInstanceType.Unknown
    End Function

    ''' <summary>ログテキストから直接インスタンス種別を得る。</summary>
    Public Function ExtractInstanceType(logText As String) As VrChatInstanceType
        Return ParseInstanceType(ExtractLocationString(logText))
    End Function

    ''' <summary>ログテキストからルーティング文脈をまとめて得る。</summary>
    Public Function ParseRoutingContext(logText As String) As RoutingContext
        Dim location As String = ExtractLocationString(logText)
        Return New RoutingContext With {
            .WorldName = ExtractWorldName(logText),
            .LocationString = location,
            .InstanceType = ParseInstanceType(location)}
    End Function

End Module

''' <summary>
''' 振り分けルール1件 (hub467)。送信先はサーバー名で参照する。
''' Webhook URL は含まない (ルールファイルに秘密情報を残さない)。
''' WorldNamePattern が空なら全ワールド、InstanceType が空なら全種別。
''' ワールド名パターンは * をワイルドカードとする部分一致 (大文字小文字不問)。
''' </summary>
Public Class RoutingRule
    Public Property DestinationName As String = String.Empty
    Public Property WorldNamePattern As String = String.Empty
    Public Property InstanceType As String = String.Empty

    Public Overrides Function ToString() As String
        Dim world As String = If(String.IsNullOrEmpty(WorldNamePattern), "*", WorldNamePattern)
        Dim inst As String = If(String.IsNullOrEmpty(InstanceType), "*", InstanceType)
        Return DestinationName & "  |  world: " & world & "  |  instance: " & inst
    End Function
End Class

''' <summary>
''' Webhook 自動振り分け (hub467)。
''' ルールが無い送信先は従来どおり常に送信対象 (後方互換)。
''' ルールが1件以上ある送信先は、いずれかのルールに一致したときだけ対象になる
''' (同一送信先の複数ルールは OR)。存在しない送信先名のルールは無視する。
''' </summary>
Public Module WebhookRouter

    ''' <summary>ワールド名パターンの一致判定 (* = 任意文字列、大文字小文字不問)。</summary>
    Public Function MatchesWorldPattern(pattern As String, worldName As String) As Boolean
        If String.IsNullOrEmpty(pattern) Then Return True
        If worldName Is Nothing Then worldName = String.Empty
        Dim trimmed As String = pattern.Trim()
        If trimmed = "*" Then Return True
        Dim regexPattern As String = "^" &
            String.Join(".*", trimmed.Split("*"c).Select(Function(p) Regex.Escape(p))) & "$"
        Return Regex.IsMatch(worldName, regexPattern, RegexOptions.IgnoreCase)
    End Function

    ''' <summary>ルール1件の一致判定。</summary>
    Public Function RuleMatches(rule As RoutingRule, worldName As String,
                                instanceType As VrChatInstanceType) As Boolean
        If rule Is Nothing Then Return False
        If Not MatchesWorldPattern(rule.WorldNamePattern, worldName) Then Return False
        If Not String.IsNullOrEmpty(rule.InstanceType) Then
            Dim wanted As VrChatInstanceType
            If Not [Enum].TryParse(rule.InstanceType, True, wanted) Then Return False
            If wanted <> instanceType Then Return False
        End If
        Return True
    End Function

    ''' <summary>送信対象の送信先だけを返す (入力順を維持)。</summary>
    Public Function SelectDestinations(destinations As List(Of SendDestination),
                                       rules As List(Of RoutingRule),
                                       worldName As String,
                                       instanceType As VrChatInstanceType) As List(Of SendDestination)
        Dim result As New List(Of SendDestination)
        If destinations Is Nothing Then Return result
        Dim safeRules As List(Of RoutingRule) = If(rules, New List(Of RoutingRule))
        For Each dest In destinations
            Dim own = safeRules.Where(
                Function(r) String.Equals(r.DestinationName, dest.ServerName,
                                          StringComparison.OrdinalIgnoreCase)).ToList()
            If own.Count = 0 Then
                result.Add(dest) ' ルール無し = 常に対象 (従来動作)
            ElseIf own.Any(Function(r) RuleMatches(r, worldName, instanceType)) Then
                result.Add(dest)
            End If
        Next
        Return result
    End Function

    ''' <summary>
    ''' ルーティング保留項目の再送可否と送信先を決める。
    ''' ワールド名が解決できていない場合は False を返し、呼び出し側は
    ''' 送信せず項目を保留のまま残すこと (ルーティング未評価のまま
    ''' 全送信先へ送ることはしない = 安全側)。解決できた場合のみ
    ''' ルール評価済みの送信先を selected へ返す (0件もありうる)。
    ''' </summary>
    Public Function TrySelectRoutingPendingDestinations(
            destinations As List(Of SendDestination),
            rules As List(Of RoutingRule),
            resolvedWorldName As String,
            instanceType As VrChatInstanceType,
            ByRef selected As List(Of SendDestination)) As Boolean
        selected = New List(Of SendDestination)
        If String.IsNullOrEmpty(resolvedWorldName) Then Return False
        selected = SelectDestinations(destinations, rules, resolvedWorldName, instanceType)
        Return True
    End Function

End Module

''' <summary>
''' 振り分けルールの保存・読み込み (RoutingRules.json)。
''' ルールはサーバー名・パターン・種別名だけなので秘密情報は含まれない。
''' 破損時は SettingsFileGuard で退避してから空として扱う (既存方針)。
''' </summary>
Public Class RoutingRuleStore

    Private ReadOnly filePath As String
    Private ReadOnly rules As New List(Of RoutingRule)

    Public Sub New(filePath As String)
        Me.filePath = filePath
    End Sub

    Public Function Snapshot() As List(Of RoutingRule)
        Return New List(Of RoutingRule)(rules)
    End Function

    Public Sub Load()
        rules.Clear()
        Try
            If Not File.Exists(filePath) Then Return
            Dim json As String = File.ReadAllText(filePath)
            If String.IsNullOrWhiteSpace(json) Then Return
            Dim array = JArray.Parse(json)
            For Each item In array.OfType(Of JObject)()
                Dim rule As New RoutingRule With {
                    .DestinationName = GetJsonString(item, "DestinationName"),
                    .WorldNamePattern = GetJsonString(item, "WorldNamePattern"),
                    .InstanceType = GetJsonString(item, "InstanceType")}
                If Not String.IsNullOrEmpty(rule.DestinationName) Then
                    rules.Add(rule)
                End If
            Next
        Catch
            SettingsFileGuard.BackupCorruptFile(filePath)
            rules.Clear()
        End Try
    End Sub

    Public Sub Save()
        SettingsFileGuard.WriteAllTextAtomic(
            filePath, JsonConvert.SerializeObject(rules, Formatting.Indented))
    End Sub

    Public Sub Add(rule As RoutingRule)
        rules.Add(rule)
        Save()
    End Sub

    Public Function Remove(rule As RoutingRule) As Boolean
        If Not rules.Remove(rule) Then Return False
        Save()
        Return True
    End Function

    Private Shared Function GetJsonString(obj As JObject, key As String) As String
        Dim token = obj(key)
        If token Is Nothing OrElse token.Type = JTokenType.Null Then Return String.Empty
        Return token.ToString()
    End Function

End Class
