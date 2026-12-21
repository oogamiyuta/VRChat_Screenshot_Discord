Imports System.IO
Imports System.Text.Json
Imports System.Text.RegularExpressions

''' <summary>
''' Webhook の自動振り分け (hub task 304): ワールド名キーワードと
''' インスタンス種別で送信先を切り替える純ロジックと、ルールの永続化。
''' ルールが無い/一致しない場合は従来動作 (有効な送信先すべて+既定) を維持する。
''' 送信先は既存グリッドのサーバー名で参照し、URL 自体はここへ保存しない。
''' </summary>
Public Class RoutingRule
    ''' <summary>ワールド名に含まれるキーワード (空なら種別のみで判定)。</summary>
    Public Property WorldKeyword As String = String.Empty
    ''' <summary>インスタンス種別 (public/friends/private/invite/group、空なら全種別)。</summary>
    Public Property InstanceType As String = String.Empty
    ''' <summary>振り分け先の送信先名 (グリッドのサーバー名)。</summary>
    Public Property DestinationName As String = String.Empty
    ''' <summary>True なら一致時に送信しない。</summary>
    Public Property Suppress As Boolean = False
End Class

Public Module WebhookRouting

    Public Const MaxNamedDestinations As Integer = 3

    Private ReadOnly InstanceJoinPattern As New Regex("Joining\s+(\S+)", RegexOptions.Compiled)

    ''' <summary>VRChat のインスタンスID文字列から種別を判定する。</summary>
    Public Function ClassifyInstanceType(instanceId As String) As String
        If String.IsNullOrWhiteSpace(instanceId) Then Return "unknown"
        Dim id = instanceId.Trim()
        If id.Contains("~private(") OrElse id.Contains("~hidden(") Then Return "private"
        If id.Contains("~friends(") Then Return "friends"
        If id.Contains("~group(") Then Return "group"
        If id.Contains("~public") Then Return "public"
        ' 種別トークンが無い通常参加は invite-only 扱いのことが多い
        If id.Contains(":") Then Return "invite"
        Return "unknown"
    End Function

    ''' <summary>ログ行からインスタンスIDを取り出す (Joining 行)。取れなければ空。</summary>
    Public Function ExtractInstanceId(logLine As String) As String
        If String.IsNullOrEmpty(logLine) Then Return String.Empty
        Dim match = InstanceJoinPattern.Match(logLine)
        If Not match.Success Then Return String.Empty
        Return match.Groups(1).Value.Trim()
    End Function

    ''' <summary>ルールがワールド名と種別に一致するか。</summary>
    Public Function RuleMatches(rule As RoutingRule, worldName As String, instanceType As String) As Boolean
        If rule Is Nothing Then Return False
        If Not String.IsNullOrWhiteSpace(rule.WorldKeyword) Then
            If String.IsNullOrEmpty(worldName) OrElse
               worldName.IndexOf(rule.WorldKeyword.Trim(), StringComparison.OrdinalIgnoreCase) < 0 Then
                Return False
            End If
        End If
        If Not String.IsNullOrWhiteSpace(rule.InstanceType) Then
            If Not String.Equals(rule.InstanceType.Trim(), If(instanceType, ""),
                                 StringComparison.OrdinalIgnoreCase) Then
                Return False
            End If
        End If
        Return True
    End Function

    ''' <summary>
    ''' 送信先を決定する。
    ''' - 一致するルールが最初に見つかればそれを適用 (Suppress なら送信しない=空、
    '''   送信先名が有効送信先にあればその1件だけ、無ければ従来動作へフォールバック)
    ''' - ルールが無ければ既定送信先 (defaultName) があればその1件、無ければ全送信先
    ''' </summary>
    Public Function ResolveDestinations(destinations As List(Of SendDestination),
                                        rules As List(Of RoutingRule),
                                        worldName As String,
                                        instanceType As String,
                                        Optional defaultName As String = "") As List(Of SendDestination)
        Dim all As New List(Of SendDestination)()
        If destinations IsNot Nothing Then all.AddRange(destinations)
        If all.Count = 0 Then Return all

        If rules IsNot Nothing Then
            For Each rule In rules
                If RuleMatches(rule, worldName, instanceType) Then
                    If rule.Suppress Then Return New List(Of SendDestination)()
                    Dim named = all.Where(Function(d) String.Equals(d.ServerName, rule.DestinationName,
                                          StringComparison.OrdinalIgnoreCase)).ToList()
                    If named.Count > 0 Then Return named
                    ' 参照先が無いルールは誤送信防止のため無視し、従来動作へ落とす
                    Exit For
                End If
            Next
        End If

        If Not String.IsNullOrWhiteSpace(defaultName) Then
            Dim def = all.Where(Function(d) String.Equals(d.ServerName, defaultName,
                                StringComparison.OrdinalIgnoreCase)).ToList()
            If def.Count > 0 Then Return def
        End If
        Return all
    End Function

    ''' <summary>
    ''' 名前付き送信先 (最大3件) の検証。名前の重複と件数超過を日本語で返す (問題なければ空)。
    ''' </summary>
    Public Function ValidateNamedDestinations(names As IEnumerable(Of String)) As String
        Dim list = names.Where(Function(n) Not String.IsNullOrWhiteSpace(n)).
                         Select(Function(n) n.Trim()).ToList()
        If list.Count > MaxNamedDestinations Then
            Return "名前付き送信先は最大" & MaxNamedDestinations.ToString() & "件までです。"
        End If
        Dim dup = list.GroupBy(Function(n) n, StringComparer.OrdinalIgnoreCase).
                       Where(Function(g) g.Count() > 1).Select(Function(g) g.Key).FirstOrDefault()
        If dup IsNot Nothing Then Return "送信先名が重複しています: " & dup
        Return String.Empty
    End Function

End Module

''' <summary>振り分けルールと既定送信先の永続化 (JSON、URLは含まない)。</summary>
Public Class RoutingRuleStore
    Private ReadOnly _path As String
    Public Property Rules As New List(Of RoutingRule)()
    Public Property DefaultDestinationName As String = String.Empty

    Public Sub New(path As String)
        _path = path
    End Sub

    Private Class StoreData
        Public Property Rules As List(Of RoutingRule) = New List(Of RoutingRule)()
        Public Property DefaultDestinationName As String = String.Empty
    End Class

    Public Sub Load()
        Rules = New List(Of RoutingRule)()
        DefaultDestinationName = String.Empty
        Try
            If File.Exists(_path) Then
                Dim data = JsonSerializer.Deserialize(Of StoreData)(File.ReadAllText(_path))
                If data IsNot Nothing Then
                    If data.Rules IsNot Nothing Then Rules = data.Rules
                    DefaultDestinationName = If(data.DefaultDestinationName, String.Empty)
                End If
            End If
        Catch
            ' 壊れたルールファイルは従来動作 (全送信先) へ落とす
            Rules = New List(Of RoutingRule)()
            DefaultDestinationName = String.Empty
        End Try
    End Sub

    Public Sub Save()
        Dim dir = Path.GetDirectoryName(_path)
        If Not String.IsNullOrEmpty(dir) Then Directory.CreateDirectory(dir)
        Dim data As New StoreData With {.Rules = Rules, .DefaultDestinationName = DefaultDestinationName}
        Dim json = JsonSerializer.Serialize(data, New JsonSerializerOptions With {.WriteIndented = True})
        Dim tempPath = _path & ".tmp"
        File.WriteAllText(tempPath, json, New Text.UTF8Encoding(False))
        File.Move(tempPath, _path, True)
    End Sub

    ''' <summary>
    ''' ルールのテキスト表現 (1行1ルール: キーワード|種別|送信先名、送信先名の代わりに「送信しない」も可)
    ''' をパースする。空行と # 始まりは無視する。
    ''' </summary>
    Public Shared Function ParseRulesText(text As String) As List(Of RoutingRule)
        Dim result As New List(Of RoutingRule)()
        If String.IsNullOrWhiteSpace(text) Then Return result
        For Each rawLine In text.Replace(vbCrLf, vbLf).Split(vbLf)
            Dim line = rawLine.Trim()
            If line = "" OrElse line.StartsWith("#") Then Continue For
            Dim parts = line.Split("|"c)
            If parts.Length < 3 Then Continue For
            Dim dest = parts(2).Trim()
            Dim rule As New RoutingRule With {
                .WorldKeyword = parts(0).Trim(),
                .InstanceType = parts(1).Trim(),
                .DestinationName = If(dest = "送信しない", String.Empty, dest),
                .Suppress = (dest = "送信しない")}
            result.Add(rule)
        Next
        Return result
    End Function

    Public Shared Function RulesToText(rules As IEnumerable(Of RoutingRule)) As String
        Dim lines As New List(Of String)()
        If rules IsNot Nothing Then
            For Each rule In rules
                Dim dest = If(rule.Suppress, "送信しない", rule.DestinationName)
                lines.Add(rule.WorldKeyword & "|" & rule.InstanceType & "|" & dest)
            Next
        End If
        Return String.Join(Environment.NewLine, lines)
    End Function
End Class
