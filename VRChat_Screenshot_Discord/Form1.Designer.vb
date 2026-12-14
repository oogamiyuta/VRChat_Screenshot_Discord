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
        rootLayout = New TableLayoutPanel()
        headerLayout = New TableLayoutPanel()
        Compression = New CheckBox()
        pathLayout = New TableLayoutPanel()
        TabPage2 = New TabPage()
        DataGridView1 = New DataGridView()
        TabControl1.SuspendLayout()
        TabPage1.SuspendLayout()
        rootLayout.SuspendLayout()
        headerLayout.SuspendLayout()
        pathLayout.SuspendLayout()
        TabPage2.SuspendLayout()
        CType(DataGridView1, ComponentModel.ISupportInitialize).BeginInit()
        SuspendLayout()
        ' 
        ' Label1
        ' 
        Label1.Anchor = AnchorStyles.Right
        Label1.AutoSize = True
        Label1.Location = New Point(199, 7)
        Label1.Margin = New Padding(0, 2, 6, 2)
        Label1.Name = "Label1"
        Label1.Size = New Size(137, 12)
        Label1.TabIndex = 8
        Label1.Text = "言語/Language/语言/언어"
        Label1.TextAlign = ContentAlignment.MiddleRight
        ' 
        ' Label2
        ' 
        Label2.Anchor = AnchorStyles.Left
        Label2.AutoSize = True
        Label2.Location = New Point(0, 30)
        Label2.Margin = New Padding(0, 6, 0, 2)
        Label2.Name = "Label2"
        Label2.Size = New Size(123, 12)
        Label2.TabIndex = 7
        Label2.Text = "VRChat画像フォルダパス"
        ' 
        ' ListBox1
        ' 
        ListBox1.Dock = DockStyle.Fill
        ListBox1.FormattingEnabled = True
        ListBox1.IntegralHeight = False
        ListBox1.Location = New Point(0, 74)
        ListBox1.Margin = New Padding(0, 6, 0, 0)
        ListBox1.Name = "ListBox1"
        ListBox1.Size = New Size(578, 176)
        ListBox1.TabIndex = 6
        ' 
        ' TextBox1
        ' 
        TextBox1.Anchor = AnchorStyles.Left Or AnchorStyles.Right
        TextBox1.Location = New Point(0, 2)
        TextBox1.Margin = New Padding(0, 2, 6, 2)
        TextBox1.Name = "TextBox1"
        TextBox1.Size = New Size(470, 19)
        TextBox1.TabIndex = 5
        ' 
        ' Button1
        ' 
        Button1.Anchor = AnchorStyles.Left Or AnchorStyles.Right
        Button1.AutoSize = True
        Button1.AutoSizeMode = AutoSizeMode.GrowAndShrink
        Button1.Location = New Point(475, 2)
        Button1.Margin = New Padding(0, 2, 0, 2)
        Button1.MinimumSize = New Size(96, 22)
        Button1.Name = "Button1"
        Button1.Padding = New Padding(10, 0, 10, 0)
        Button1.Size = New Size(103, 22)
        Button1.TabIndex = 3
        Button1.Text = "監視開始"
        Button1.UseVisualStyleBackColor = True
        ' 
        ' UpdateLinkButton
        ' 
        UpdateLinkButton.Anchor = AnchorStyles.Left
        UpdateLinkButton.AutoSize = True
        UpdateLinkButton.AutoSizeMode = AutoSizeMode.GrowAndShrink
        UpdateLinkButton.Location = New Point(475, 2)
        UpdateLinkButton.Margin = New Padding(6, 2, 0, 2)
        UpdateLinkButton.MinimumSize = New Size(90, 22)
        UpdateLinkButton.Name = "UpdateLinkButton"
        UpdateLinkButton.Padding = New Padding(8, 0, 8, 0)
        UpdateLinkButton.Size = New Size(103, 22)
        UpdateLinkButton.TabIndex = 2
        UpdateLinkButton.Text = "更新をダウンロード"
        UpdateLinkButton.UseVisualStyleBackColor = True
        ' 
        ' ComboBoxLanguage
        ' 
        ComboBoxLanguage.Anchor = AnchorStyles.Left
        ComboBoxLanguage.DropDownStyle = ComboBoxStyle.DropDownList
        ComboBoxLanguage.FormattingEnabled = True
        ComboBoxLanguage.Location = New Point(341, 3)
        ComboBoxLanguage.Margin = New Padding(0, 2, 0, 2)
        ComboBoxLanguage.Name = "ComboBoxLanguage"
        ComboBoxLanguage.Size = New Size(100, 20)
        ComboBoxLanguage.TabIndex = 1
        ' 
        ' TabControl1
        ' 
        TabControl1.Controls.Add(TabPage1)
        TabControl1.Controls.Add(TabPage2)
        TabControl1.Dock = DockStyle.Fill
        TabControl1.Location = New Point(0, 0)
        TabControl1.Margin = New Padding(3, 2, 3, 2)
        TabControl1.Name = "TabControl1"
        TabControl1.SelectedIndex = 0
        TabControl1.Size = New Size(700, 360)
        TabControl1.TabIndex = 9
        ' 
        ' TabPage1
        ' 
        TabPage1.Controls.Add(rootLayout)
        TabPage1.Location = New Point(4, 22)
        TabPage1.Margin = New Padding(3, 2, 3, 2)
        TabPage1.Name = "TabPage1"
        TabPage1.Padding = New Padding(7, 6, 7, 6)
        TabPage1.Size = New Size(592, 262)
        TabPage1.TabIndex = 0
        TabPage1.Text = "TabPage1"
        TabPage1.UseVisualStyleBackColor = True
        ' 
        ' rootLayout
        ' 
        rootLayout.ColumnCount = 1
        rootLayout.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100F))
        rootLayout.Controls.Add(headerLayout, 0, 0)
        rootLayout.Controls.Add(Label2, 0, 1)
        rootLayout.Controls.Add(pathLayout, 0, 2)
        rootLayout.Controls.Add(ListBox1, 0, 3)
        rootLayout.Dock = DockStyle.Fill
        rootLayout.Location = New Point(7, 6)
        rootLayout.Margin = New Padding(0)
        rootLayout.Name = "rootLayout"
        rootLayout.RowCount = 4
        rootLayout.RowStyles.Add(New RowStyle())
        rootLayout.RowStyles.Add(New RowStyle())
        rootLayout.RowStyles.Add(New RowStyle())
        rootLayout.RowStyles.Add(New RowStyle(SizeType.Percent, 100F))
        rootLayout.Size = New Size(578, 250)
        rootLayout.TabIndex = 0
        ' 
        ' headerLayout
        ' 
        headerLayout.AutoSize = True
        headerLayout.AutoSizeMode = AutoSizeMode.GrowAndShrink
        headerLayout.ColumnCount = 5
        headerLayout.ColumnStyles.Add(New ColumnStyle())
        headerLayout.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100F))
        headerLayout.ColumnStyles.Add(New ColumnStyle())
        headerLayout.ColumnStyles.Add(New ColumnStyle())
        headerLayout.ColumnStyles.Add(New ColumnStyle())
        headerLayout.Controls.Add(Compression, 0, 0)
        headerLayout.Controls.Add(Label1, 2, 0)
        headerLayout.Controls.Add(ComboBoxLanguage, 3, 0)
        headerLayout.Controls.Add(UpdateLinkButton, 4, 0)
        headerLayout.Dock = DockStyle.Fill
        headerLayout.Location = New Point(0, 0)
        headerLayout.Margin = New Padding(0)
        headerLayout.Name = "headerLayout"
        headerLayout.RowCount = 1
        headerLayout.RowStyles.Add(New RowStyle())
        headerLayout.Size = New Size(578, 26)
        headerLayout.TabIndex = 0
        ' 
        ' Compression
        ' 
        Compression.Anchor = AnchorStyles.Left
        Compression.AutoSize = True
        Compression.Location = New Point(0, 5)
        Compression.Margin = New Padding(0, 2, 12, 2)
        Compression.Name = "Compression"
        Compression.Size = New Size(77, 16)
        Compression.TabIndex = 9
        Compression.Text = "10MB圧縮"
        Compression.UseVisualStyleBackColor = True
        ' 
        ' pathLayout
        ' 
        pathLayout.AutoSize = True
        pathLayout.AutoSizeMode = AutoSizeMode.GrowAndShrink
        pathLayout.ColumnCount = 2
        pathLayout.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100F))
        pathLayout.ColumnStyles.Add(New ColumnStyle())
        pathLayout.Controls.Add(TextBox1, 0, 0)
        pathLayout.Controls.Add(Button1, 1, 0)
        pathLayout.Dock = DockStyle.Fill
        pathLayout.Location = New Point(0, 44)
        pathLayout.Margin = New Padding(0)
        pathLayout.Name = "pathLayout"
        pathLayout.RowCount = 1
        pathLayout.RowStyles.Add(New RowStyle())
        pathLayout.Size = New Size(578, 26)
        pathLayout.TabIndex = 8
        ' 
        ' TabPage2
        ' 
        TabPage2.Controls.Add(DataGridView1)
        TabPage2.Location = New Point(4, 22)
        TabPage2.Margin = New Padding(3, 2, 3, 2)
        TabPage2.Name = "TabPage2"
        TabPage2.Padding = New Padding(7, 6, 7, 6)
        TabPage2.Size = New Size(592, 262)
        TabPage2.TabIndex = 1
        TabPage2.Text = "TabPage2"
        TabPage2.UseVisualStyleBackColor = True
        ' 
        ' DataGridView1
        ' 
        DataGridView1.AllowUserToOrderColumns = True
        DataGridView1.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize
        DataGridView1.Dock = DockStyle.Fill
        DataGridView1.Location = New Point(7, 6)
        DataGridView1.Margin = New Padding(0)
        DataGridView1.Name = "DataGridView1"
        DataGridView1.Size = New Size(578, 250)
        DataGridView1.TabIndex = 0
        ' 
        ' Form1
        ' 
        AutoScaleDimensions = New SizeF(7F, 15F)
        AutoScaleMode = AutoScaleMode.Font
        ClientSize = New Size(700, 360)
        Controls.Add(TabControl1)
        Icon = CType(resources.GetObject("$this.Icon"), Icon)
        Margin = New Padding(3, 2, 3, 2)
        MinimumSize = New Size(660, 340)
        Name = "Form1"
        Text = "VRChat写真をDiscordにアップ "
        TabControl1.ResumeLayout(False)
        TabPage1.ResumeLayout(False)
        rootLayout.ResumeLayout(False)
        rootLayout.PerformLayout()
        headerLayout.ResumeLayout(False)
        headerLayout.PerformLayout()
        pathLayout.ResumeLayout(False)
        pathLayout.PerformLayout()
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
    Friend WithEvents rootLayout As TableLayoutPanel
    Friend WithEvents headerLayout As TableLayoutPanel
    Friend WithEvents pathLayout As TableLayoutPanel
End Class
