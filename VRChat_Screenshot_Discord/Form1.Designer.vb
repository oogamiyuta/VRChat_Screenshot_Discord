<Global.Microsoft.VisualBasic.CompilerServices.DesignerGenerated()>
Partial Class Form1
    Inherits System.Windows.Forms.Form

    'Form overrides dispose to clean up the component list.
    <System.Diagnostics.DebuggerNonUserCode()>
    Protected Overrides Sub Dispose(ByVal disposing As Boolean)
        Try
            If disposing AndAlso components IsNot Nothing Then
                components.Dispose()
            End If
        Finally
            MyBase.Dispose(disposing)
        End Try
    End Sub

    'Required by the Windows Form Designer
    Private components As System.ComponentModel.IContainer

    'NOTE: The following procedure is required by the Windows Form Designer
    'It can be modified using the Windows Form Designer.
    'Do not modify it using the code editor.
    <System.Diagnostics.DebuggerStepThrough()>
    Private Sub InitializeComponent()
        Dim resources As System.ComponentModel.ComponentResourceManager = New System.ComponentModel.ComponentResourceManager(GetType(Form1))
        Label1 = New Label()
        Label2 = New Label()
        ListBox1 = New ListBox()
        TextBox1 = New TextBox()
        Button1 = New Button()
        UpdateLinkButton = New Button()
        ComboBoxLanguage = New ComboBox()
        TabControl1 = New TabControl()
        TabPage1 = New TabPage()
        Compression = New CheckBox()
        TabPage2 = New TabPage()
        DataGridView1 = New DataGridView()
        ' レイアウトは TableLayoutPanel で組み、言語ごとの文字数差で
        ' 文字切れ・重なりが起きないようにする (固定座標は使わない)
        Dim rootLayout As New TableLayoutPanel()
        Dim headerLayout As New TableLayoutPanel()
        Dim pathLayout As New TableLayoutPanel()
        TabControl1.SuspendLayout()
        TabPage1.SuspendLayout()
        TabPage2.SuspendLayout()
        CType(DataGridView1, ComponentModel.ISupportInitialize).BeginInit()
        SuspendLayout()
        '
        ' Compression
        '
        Compression.Anchor = AnchorStyles.Left
        Compression.AutoSize = True
        Compression.Margin = New Padding(0, 3, 12, 3)
        Compression.Name = "Compression"
        Compression.TabIndex = 9
        Compression.Text = "10MB圧縮"
        Compression.UseVisualStyleBackColor = True
        '
        ' Label1
        '
        Label1.Anchor = AnchorStyles.Right
        Label1.AutoSize = True
        Label1.Margin = New Padding(12, 3, 6, 3)
        Label1.Name = "Label1"
        Label1.TabIndex = 8
        Label1.Text = "言語/Language/语言/언어"
        Label1.TextAlign = ContentAlignment.MiddleRight
        '
        ' ComboBoxLanguage
        '
        ComboBoxLanguage.Anchor = AnchorStyles.Left
        ComboBoxLanguage.FormattingEnabled = True
        ComboBoxLanguage.Margin = New Padding(0, 3, 6, 3)
        ComboBoxLanguage.Name = "ComboBoxLanguage"
        ComboBoxLanguage.Size = New Size(150, 23)
        ComboBoxLanguage.TabIndex = 1
        '
        ' UpdateLinkButton
        '
        UpdateLinkButton.Anchor = AnchorStyles.Left
        UpdateLinkButton.AutoSize = True
        UpdateLinkButton.AutoSizeMode = AutoSizeMode.GrowAndShrink
        UpdateLinkButton.Margin = New Padding(0, 3, 0, 3)
        UpdateLinkButton.MinimumSize = New Size(110, 25)
        UpdateLinkButton.Name = "UpdateLinkButton"
        UpdateLinkButton.TabIndex = 2
        UpdateLinkButton.Text = "更新をダウンロード"
        UpdateLinkButton.UseVisualStyleBackColor = True
        '
        ' headerLayout (圧縮チェック / 言語ラベル / 言語選択 / 更新ボタン)
        '
        headerLayout.ColumnCount = 4
        headerLayout.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        headerLayout.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100.0F))
        headerLayout.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        headerLayout.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        headerLayout.Controls.Add(Compression, 0, 0)
        headerLayout.Controls.Add(Label1, 1, 0)
        headerLayout.Controls.Add(ComboBoxLanguage, 2, 0)
        headerLayout.Controls.Add(UpdateLinkButton, 3, 0)
        headerLayout.Dock = DockStyle.Fill
        headerLayout.Margin = New Padding(0)
        headerLayout.Name = "headerLayout"
        headerLayout.RowCount = 1
        headerLayout.Size = New Size(676, 31)
        headerLayout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        '
        ' Label2
        '
        Label2.Anchor = AnchorStyles.Left
        Label2.AutoSize = True
        Label2.Margin = New Padding(0, 6, 0, 3)
        Label2.Name = "Label2"
        Label2.TabIndex = 7
        Label2.Text = "VRChat画像フォルダパス"
        '
        ' TextBox1
        '
        TextBox1.Dock = DockStyle.Fill
        TextBox1.Margin = New Padding(0, 3, 6, 3)
        TextBox1.Name = "TextBox1"
        TextBox1.TabIndex = 5
        '
        ' Button1
        '
        Button1.Anchor = AnchorStyles.Left
        Button1.AutoSize = True
        Button1.AutoSizeMode = AutoSizeMode.GrowAndShrink
        Button1.Margin = New Padding(0, 3, 0, 3)
        Button1.MinimumSize = New Size(120, 25)
        Button1.Name = "Button1"
        Button1.TabIndex = 3
        Button1.Text = "監視開始"
        Button1.UseVisualStyleBackColor = True
        '
        ' pathLayout (フォルダパス入力 / 監視開始ボタン)
        '
        pathLayout.ColumnCount = 2
        pathLayout.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100.0F))
        pathLayout.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        pathLayout.Controls.Add(TextBox1, 0, 0)
        pathLayout.Controls.Add(Button1, 1, 0)
        pathLayout.Dock = DockStyle.Fill
        pathLayout.Margin = New Padding(0)
        pathLayout.Name = "pathLayout"
        pathLayout.RowCount = 1
        pathLayout.Size = New Size(676, 31)
        pathLayout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        '
        ' ListBox1
        '
        ListBox1.Dock = DockStyle.Fill
        ListBox1.FormattingEnabled = True
        ListBox1.ItemHeight = 15
        ListBox1.Margin = New Padding(0, 6, 0, 0)
        ListBox1.Name = "ListBox1"
        ListBox1.TabIndex = 6
        '
        ' rootLayout
        '
        rootLayout.ColumnCount = 1
        rootLayout.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100.0F))
        rootLayout.Controls.Add(headerLayout, 0, 0)
        rootLayout.Controls.Add(Label2, 0, 1)
        rootLayout.Controls.Add(pathLayout, 0, 2)
        rootLayout.Controls.Add(ListBox1, 0, 3)
        rootLayout.Dock = DockStyle.Fill
        rootLayout.Margin = New Padding(0)
        rootLayout.Name = "rootLayout"
        rootLayout.RowCount = 4
        rootLayout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        rootLayout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        rootLayout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        rootLayout.RowStyles.Add(New RowStyle(SizeType.Percent, 100.0F))
        '
        ' TabPage1
        '
        TabPage1.Controls.Add(rootLayout)
        TabPage1.Location = New Point(4, 24)
        TabPage1.Name = "TabPage1"
        TabPage1.Padding = New Padding(8)
        TabPage1.Size = New Size(692, 332)
        TabPage1.TabIndex = 0
        TabPage1.Text = "TabPage1"
        TabPage1.UseVisualStyleBackColor = True
        '
        ' DataGridView1
        '
        DataGridView1.AllowUserToOrderColumns = True
        DataGridView1.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize
        DataGridView1.Dock = DockStyle.Fill
        DataGridView1.Location = New Point(8, 8)
        DataGridView1.Margin = New Padding(0)
        DataGridView1.Name = "DataGridView1"
        DataGridView1.Size = New Size(676, 316)
        DataGridView1.TabIndex = 0
        '
        ' TabPage2
        '
        TabPage2.Controls.Add(DataGridView1)
        TabPage2.Location = New Point(4, 24)
        TabPage2.Name = "TabPage2"
        TabPage2.Padding = New Padding(8)
        TabPage2.Size = New Size(692, 332)
        TabPage2.TabIndex = 1
        TabPage2.Text = "TabPage2"
        TabPage2.UseVisualStyleBackColor = True
        '
        ' TabControl1
        '
        TabControl1.Controls.Add(TabPage1)
        TabControl1.Controls.Add(TabPage2)
        TabControl1.Dock = DockStyle.Fill
        TabControl1.Location = New Point(0, 0)
        TabControl1.Name = "TabControl1"
        TabControl1.SelectedIndex = 0
        TabControl1.Size = New Size(700, 360)
        TabControl1.TabIndex = 9
        '
        ' Form1
        '
        AutoScaleDimensions = New SizeF(7F, 15F)
        AutoScaleMode = AutoScaleMode.Font
        ClientSize = New Size(700, 360)
        Controls.Add(TabControl1)
        Icon = CType(resources.GetObject("$this.Icon"), Icon)
        MinimumSize = New Size(660, 340)
        Name = "Form1"
        Text = "VRChat写真をDiscordにアップ "
        TabControl1.ResumeLayout(False)
        TabPage1.ResumeLayout(False)
        TabPage1.PerformLayout()
        TabPage2.ResumeLayout(False)
        CType(DataGridView1, ComponentModel.ISupportInitialize).EndInit()
        ResumeLayout(False)
    End Sub

    Friend WithEvents Label1 As Label
    Friend WithEvents Label2 As Label
    Friend WithEvents ListBox1 As ListBox
    Friend WithEvents TextBox1 As TextBox

    Private Sub TextBox1_TextChanged(sender As Object, e As EventArgs) Handles TextBox1.TextChanged

    End Sub
    Friend WithEvents Button1 As Button
    Friend WithEvents UpdateLinkButton As Button
    Friend WithEvents ComboBoxLanguage As ComboBox
    Friend WithEvents TabPage1 As TabPage
    Friend WithEvents TabPage2 As TabPage
    Friend WithEvents DataGridView1 As DataGridView
    Public WithEvents TabControl1 As TabControl
    Friend WithEvents Compression As CheckBox
End Class
