# Anti-AI-slop design and Before/After XAML patterns

AI-generated UI clutter appears when layouts default to generic web templates instead of content hierarchy, Windows 11 conventions, and visual restraint.

## Web and desktop AI slop taxonomy

| Anti-pattern | Web origin | Desktop WPF manifestation | Fluent fix |
| :--- | :--- | :--- | :--- |
| Cardocalypse (box-in-box) | Rounded bordered cards nested two or three layers deep around every metric and input. | A `ContentDialog` containing outer cards that contain inner borders around each `RadioButton` or hint. | Keep card depth at most `1`. Group inside one container using `1px` `DividerStrokeColorDefaultBrush` lines or whitespace. |
| Pill soup | Multiple `"New"`, `"Beta"`, or `"Pro"` chips beside every heading. | Wrapping counts, timestamps, step totals, builds, cache sizes, or packaging tokens in `SubtlePillStyle` borders. | Use pills only for risk and live status (`RiskBadge`, `StateBadge`). Put routine metadata in `Caption` text joined by ` · `. |
| Density disconnect | Large `py-24` section margins paired with cramped card interiors. | Padding of `20,16` on single-line rows, or wide page margins stacked with `24px` inner gaps around tight multi-line blocks. | Use `16,12` row padding, `4px` to `8px` intra-group gaps, and `16px` to `20px` section gaps. |
| Ghost card | Faint `1px` border combined with a wide blurred shadow. | Adding `DropShadowEffect` onto cards that already have `CardStrokeColorDefaultBrush`. | Use `1px` `CardStrokeColorDefaultBrush` and `CardBackgroundFillColorDefaultBrush` on resting cards. Reserve shadows for popups and dialogs. |
| Web SaaS palette | Purple-to-blue gradients, `#0F172A` navy backgrounds, cyan accents, or frosted-glass blur. | Hardcoding flashy blue backgrounds, cyan headings, or decorative accent stripes along card edges. | Use Dark (`#202020`) and Light (`#FAFAFA`) `{DynamicResource}` tokens. Reserve accent colors for primary actions and active states. |
| Decorative icon spam | Tiny rounded icon boxes beside every label, chip, and metadata line. | Placing a `SymbolIcon` inside every metadata pill and secondary label. | Place icons on navigation items, `CardControl` or `CardAction` anchors, primary buttons, and warning alerts. |
| Uniform grids | Forcing unequal data blocks into identical `3x1` or `3x2` icon-card grids. | Putting hardware specs, system status, and action links into matching pill-filled cards. | Match container layout to data, using two-column aligned key-value rows for specs, `CardAction` for launchers, and horizontal rows for lists. |
| Flat hierarchy and raw tokens | Uniform gray text across all tiers, or unformatted strings shown verbatim. | Using `TextFillColorDisabledBrush` on readable text, or printing raw `CN=` certificates and `Neutral` tokens. | Use `BodyStrong`, `Body`, and `Caption` (`TextFillColorSecondaryBrush`). Format technical values and add `TextTrimming="CharacterEllipsis"` with `ToolTip`. |
| Accent and button inflation | Multiple glowing primary CTAs, accent chips, and mixed button treatments competing per screen. | Two or more `Appearance="Primary"` buttons in one view, hardcoded `#FFD114`, or `3+` button styles in a toolbar. | Keep at most one `Primary` button per focal region, `Secondary` for secondary labeled actions, and `TransparentButtonStyle` for `32x32` row icon actions. |
| Vague copy and unlabeled icon controls | `"Learn more"`/`"OK"` buttons, ALL CAPS tags, and icon buttons without accessible names. | Buttons reading `"OK"`/`"More"`, uppercase labels, or icon-only `TransparentButtonStyle` actions lacking `ToolTip` and `AutomationProperties.Name`. | Use verb+object `{ext:Loc ...}` labels in sentence case, concrete noun headings, and pair every icon-only button with `ToolTip` and `AutomationProperties.Name`. |

## Lessons from Windows 11 references

These principles come from studying WinUI 3 Gallery (Light and Dark), Fluent 2 system templates, the Windows 11 Dark Properties dialog, and Microsoft Store:

1. **WinUI 3 Gallery (Light and Dark).** The left navigation rail sits directly on Mica with no card boxes around menu groups. Feature tiles show one icon, one concise title, a two-line caption, and one subtle corner indicator. Sample rows use a horizontal layout (`Icon | Title + 1-to-2 line caption`) on `#202020` dark gray, and filter pills sit cleanly outside cards.
2. **Windows 11 Properties dialog (Dark).** There are zero nested cards inside the dialog. An icon and item title sit above a `1px` horizontal divider, followed by a two-column aligned key-value grid with `6px` to `8px` row spacing and a single accent action button.
3. **Microsoft Store (Dark).** Each section keeps one primary focal element, clean app tiles, and three clear text levels (`Title`, `Category`, `Status`) without decorative border boxes.

## Before and after XAML patterns

### Pattern A. Removing pill soup from utility list rows

#### Before (Slop)

Oversized `20,16` padding and two icon-filled `SubtlePillStyle` chips sit below a single title:

```xml
<Border Margin="0,0,0,10" Padding="20,16"
        Background="{DynamicResource CardBackgroundFillColorDefaultBrush}"
        BorderBrush="{DynamicResource CardStrokeColorDefaultBrush}"
        BorderThickness="1" CornerRadius="{StaticResource CornerRadiusMedium}">
    <Grid ColumnDefinitions="*,Auto">
        <StackPanel Grid.Column="0">
            <ui:TextBlock FontTypography="BodyStrong" Text="{Binding DisplayName}" />
            <WrapPanel Margin="0,8,0,0">
                <Border Margin="0,0,6,4" Style="{StaticResource SubtlePillStyle}">
                    <StackPanel Orientation="Horizontal">
                        <ui:SymbolIcon Margin="0,0,4,0" FontSize="12" Symbol="History24" />
                        <ui:TextBlock FontTypography="Caption" Text="{Binding DetailSummary}" />
                    </StackPanel>
                </Border>
                <Border Style="{StaticResource SubtlePillStyle}">
                    <StackPanel Orientation="Horizontal">
                        <ui:SymbolIcon Margin="0,0,4,0" FontSize="12" Symbol="Clock24" />
                        <ui:TextBlock FontTypography="Caption" Text="{Binding UpdatedAtSummary}" />
                    </StackPanel>
                </Border>
            </WrapPanel>
        </StackPanel>
    </Grid>
</Border>
```

#### After (Hybrid Fluent)

Compact `16,12` row padding, one `Caption` metadata line joined by ` · `, and consistent `4px` to `8px` button spacing keep the row scannable:

```xml
<Border Margin="0,0,0,6" Padding="16,12"
        Background="{DynamicResource CardBackgroundFillColorDefaultBrush}"
        BorderBrush="{DynamicResource CardStrokeColorDefaultBrush}"
        BorderThickness="1" CornerRadius="{StaticResource CornerRadiusMedium}">
    <Grid ColumnDefinitions="*,Auto">
        <StackPanel Grid.Column="0" VerticalAlignment="Center">
            <ui:TextBlock FontTypography="BodyStrong" Text="{Binding DisplayName}" TextTrimming="CharacterEllipsis" />
            <ui:TextBlock Margin="0,3,0,0" FontTypography="Caption"
                          Foreground="{DynamicResource TextFillColorSecondaryBrush}"
                          TextTrimming="CharacterEllipsis">
                <Run Text="{Binding DetailSummary, Mode=OneWay}" />
                <Run Text=" · " />
                <Run Text="{Binding UpdatedAtSummary, Mode=OneWay}" />
            </ui:TextBlock>
        </StackPanel>
        <StackPanel Grid.Column="1" Margin="12,0,0,0" VerticalAlignment="Center" Orientation="Horizontal">
            <ui:Button Width="32" Height="32" Margin="0,0,4,0" Padding="0"
                       Icon="{ui:SymbolIcon FolderOpen24}" Style="{StaticResource TransparentButtonStyle}"
                       ToolTip="{ext:Loc Common.Open}" />
            <ui:Button Width="32" Height="32" Margin="0,0,8,0" Padding="0"
                       Icon="{ui:SymbolIcon Delete24}" Style="{StaticResource TransparentButtonStyle}"
                       ToolTip="{ext:Loc Common.Delete}" />
            <ui:Button Appearance="Secondary" Content="{ext:Loc Common.Reset}"
                       Icon="{ui:SymbolIcon ArrowClockwise24}" />
        </StackPanel>
    </Grid>
</Border>
```

### Pattern B. Eliminating card-in-card nesting inside a dialog

#### Before (Slop)

One outer card per item contains inner `Border` boxes around every `RadioButton`:

```xml
<Border Style="{StaticResource CardSurfaceStyle}">
    <StackPanel>
        <ui:TextBlock Margin="0,0,0,8" FontTypography="BodyStrong" Text="{Binding Label}" />
        <ItemsControl ItemsSource="{Binding Choices}">
            <ItemsControl.ItemTemplate>
                <DataTemplate>
                    <Border Margin="0,0,0,6" Padding="10,8"
                            Background="{DynamicResource CardBackgroundFillColorSecondaryBrush}"
                            CornerRadius="{StaticResource CornerRadiusSmall}">
                        <RadioButton ... />
                    </Border>
                </DataTemplate>
            </ItemsControl.ItemTemplate>
        </ItemsControl>
    </StackPanel>
</Border>
```

#### After (Hybrid Fluent)

Group all option items inside one outer container separated by inset `1px` `DividerStrokeColorDefaultBrush` lines. Stretch each `RadioButton` horizontally (`HorizontalAlignment="Stretch"` and `HorizontalContentAlignment="Stretch"`) because WPF-UI's default template aligns `RadioButton` to the left:

```xml
<Border Background="{DynamicResource CardBackgroundFillColorDefaultBrush}"
        BorderBrush="{DynamicResource CardStrokeColorDefaultBrush}"
        BorderThickness="1" CornerRadius="{StaticResource CornerRadiusMedium}">
    <ItemsControl AlternationCount="2147483647" ItemsSource="{Binding Options}">
        <ItemsControl.ItemTemplate>
            <DataTemplate>
                <StackPanel>
                    <Rectangle Height="1" Margin="16,0" Fill="{DynamicResource DividerStrokeColorDefaultBrush}">
                        <Rectangle.Style>
                            <Style TargetType="Rectangle">
                                <Setter Property="Visibility" Value="Visible" />
                                <Style.Triggers>
                                    <DataTrigger Binding="{Binding (ItemsControl.AlternationIndex), RelativeSource={RelativeSource AncestorType=ContentPresenter}}" Value="0">
                                        <Setter Property="Visibility" Value="Collapsed" />
                                    </DataTrigger>
                                </Style.Triggers>
                            </Style>
                        </Rectangle.Style>
                    </Rectangle>
                    <StackPanel Margin="{StaticResource ListRowPadding}">
                        <ui:TextBlock Margin="0,0,0,8" FontTypography="BodyStrong" Text="{Binding Label}" TextWrapping="Wrap" />
                        <ItemsControl ItemsSource="{Binding Choices}">
                            <ItemsControl.ItemTemplate>
                                <DataTemplate>
                                    <RadioButton Margin="0,0,0,6" HorizontalAlignment="Stretch" HorizontalContentAlignment="Stretch"
                                                 Cursor="Hand" IsChecked="{Binding IsSelected, Mode=TwoWay}"
                                                 GroupName="{Binding DataContext.GroupName, RelativeSource={RelativeSource AncestorType=ItemsControl}}">
                                        <StackPanel Margin="4,0,0,0">
                                            <ui:TextBlock FontTypography="Body" Text="{Binding Label}" TextWrapping="Wrap" />
                                            <ui:TextBlock Margin="0,2,0,0" FontTypography="Caption"
                                                          Foreground="{DynamicResource TextFillColorSecondaryBrush}"
                                                          Text="{Binding Description}" TextWrapping="Wrap" />
                                        </StackPanel>
                                    </RadioButton>
                                </DataTemplate>
                            </ItemsControl.ItemTemplate>
                        </ItemsControl>
                    </StackPanel>
                </StackPanel>
            </DataTemplate>
        </ItemsControl.ItemTemplate>
    </ItemsControl>
</Border>
```

### Pattern C. Two-column aligned key-value grid for property details

When showing three to six structured properties inside a details view or summary block, align labels and values in a two-column grid separated by `1px` dividers instead of wrapping each field in a rounded pill:

```xml
<Grid Margin="0,8,0,0" ColumnDefinitions="120,*" RowDefinitions="Auto,Auto,Auto">
    <ui:TextBlock Grid.Row="0" Grid.Column="0" Margin="0,0,12,6" FontTypography="Caption"
                  Foreground="{DynamicResource TextFillColorSecondaryBrush}" Text="{ext:Loc Details.Label1}" />
    <ui:TextBlock Grid.Row="0" Grid.Column="1" Margin="0,0,0,6" FontTypography="Caption"
                  Text="{Binding Value1}" TextTrimming="CharacterEllipsis" />
    <Rectangle Grid.Row="1" Grid.ColumnSpan="2" Height="1" Margin="0,0,0,6"
               Fill="{DynamicResource DividerStrokeColorDefaultBrush}" />
    <ui:TextBlock Grid.Row="2" Grid.Column="0" Margin="0,0,12,0" FontTypography="Caption"
                  Foreground="{DynamicResource TextFillColorSecondaryBrush}" Text="{ext:Loc Details.Label2}" />
    <ui:TextBlock Grid.Row="2" Grid.Column="1" FontTypography="Caption"
                  Text="{Binding Value2}" TextTrimming="CharacterEllipsis" />
</Grid>
```

### Pattern D. Clean page header, filter toolbar, and aligned settings group

#### Before (Slop)

Competing `Primary` buttons, a nested `CardSurfaceStyle` wrapping the toolbar, hardcoded `#FFD114`, ALL CAPS copy, nested bordered cards inside the settings group, and an unlabeled icon button break alignment and contrast rules:

```xml
<StackPanel>
    <StackPanel Margin="0,0,0,24" Orientation="Horizontal">
        <ui:Button Appearance="Primary" Content="PROCESS" />
        <ui:Button Margin="8,0,0,0" Appearance="Primary" Content="MORE" />
    </StackPanel>

    <Border Style="{StaticResource CardSurfaceStyle}">
        <Border Padding="8,6" BorderBrush="#FFD114" BorderThickness="1" CornerRadius="4">
            <WrapPanel>
                <ui:TextBox PlaceholderText="Search..." />
                <ui:Button Style="{StaticResource TransparentButtonStyle}" Icon="{ui:SymbolIcon Filter24}" />
            </WrapPanel>
        </Border>
    </Border>

    <Border Style="{StaticResource CardSurfaceStyle}">
        <Border Margin="0,0,0,8" Padding="14" Background="{DynamicResource CardBackgroundFillColorSecondaryBrush}" CornerRadius="8">
            <ui:ToggleSwitch IsChecked="{Binding IsEnabled}" />
        </Border>
    </Border>
</StackPanel>
```

#### After (Hybrid Fluent)

One `PageHeaderStyle` (single `InfoBar` + `*,Auto` title and `Secondary`/`Primary` pair), one `ToolbarSurfaceStyle` (`ControlGap` between controls), and flat `ui:CardControl` + `ui:CardExpander` rows separated by `1px` `DividerStrokeColorDefaultBrush` keep one surface depth and one left rail:

```xml
<Grid RowDefinitions="Auto,Auto,*">
    <StackPanel Grid.Row="0" Style="{StaticResource PageHeaderStyle}">
        <ui:InfoBar
            Margin="0,0,0,12"
            IsClosable="False"
            IsOpen="{Binding ViewModel.HasNotice}"
            Message="{ext:Loc Page.Notice.Message}"
            Severity="Warning" />
        <Grid ColumnDefinitions="*,Auto">
            <StackPanel Grid.Column="0" VerticalAlignment="Center">
                <ui:TextBlock Style="{StaticResource PageTitleStyle}" Text="{ext:Loc Page.Header.Title}" />
                <ui:TextBlock Style="{StaticResource PageDescriptionStyle}" Text="{ext:Loc Page.Header.Description}" />
            </StackPanel>
            <StackPanel Grid.Column="1" Margin="12,0,0,0" VerticalAlignment="Center" Orientation="Horizontal">
                <ui:Button
                    Margin="0,0,8,0"
                    Appearance="Secondary"
                    Command="{Binding ViewModel.ResetDefaultsCommand}"
                    Content="{ext:Loc Page.Action.ResetDefaults}"
                    Cursor="Hand"
                    Icon="{ui:SymbolIcon ArrowClockwise24}" />
                <ui:Button
                    Appearance="Primary"
                    Command="{Binding ViewModel.ApplyAllCommand}"
                    Content="{ext:Loc Page.Action.ApplySelected}"
                    Cursor="Hand"
                    Foreground="{DynamicResource AccentButtonForeground}"
                    Icon="{ui:SymbolIcon ShieldCheckmark24}" />
            </StackPanel>
        </Grid>
    </StackPanel>

    <Border Grid.Row="1" Style="{StaticResource ToolbarSurfaceStyle}">
        <WrapPanel VerticalAlignment="Center" Orientation="Horizontal">
            <ui:TextBox
                Icon="{ui:SymbolIcon Search24}"
                PlaceholderText="{ext:Loc Common.Search.Placeholder}"
                Style="{StaticResource SearchBoxStyle}"
                Text="{Binding ViewModel.SearchText, UpdateSourceTrigger=PropertyChanged}" />
            <ComboBox SelectedIndex="{Binding ViewModel.SelectedFilterIndex}" ToolTip="{ext:Loc Common.Filter}" />
            <ui:Button
                Width="32"
                Height="32"
                Padding="0"
                AutomationProperties.Name="{ext:Loc Common.Reset}"
                Command="{Binding ViewModel.ClearFiltersCommand}"
                Cursor="Hand"
                Icon="{ui:SymbolIcon Filter24}"
                Style="{StaticResource TransparentButtonStyle}"
                ToolTip="{ext:Loc Common.Reset}" />
        </WrapPanel>
    </Border>

    <StackPanel Grid.Row="2">
        <ui:CardControl Margin="0,0,0,4" Icon="{ui:SymbolIcon Settings24}">
            <ui:CardControl.Header>
                <StackPanel Style="{StaticResource SettingsRowHeaderStyle}">
                    <ui:TextBlock FontTypography="BodyStrong" Text="{ext:Loc Settings.Primary.Title}" TextWrapping="Wrap" />
                    <ui:TextBlock
                        FontTypography="Caption"
                        Foreground="{DynamicResource TextFillColorSecondaryBrush}"
                        Text="{ext:Loc Settings.Primary.Description}"
                        TextWrapping="Wrap" />
                </StackPanel>
            </ui:CardControl.Header>
            <ui:ToggleSwitch
                Cursor="Hand"
                IsChecked="{Binding ViewModel.IsPrimaryEnabled, Mode=TwoWay}"
                OffContent="{ext:Loc Common.Toggle.Off}"
                OnContent="{ext:Loc Common.Toggle.On}" />
        </ui:CardControl>

        <ui:CardExpander Margin="0,0,0,4" Icon="{ui:SymbolIcon Options24}">
            <ui:CardExpander.Header>
                <StackPanel Style="{StaticResource SettingsRowHeaderStyle}">
                    <ui:TextBlock FontTypography="BodyStrong" Text="{ext:Loc Settings.Advanced.Title}" TextWrapping="Wrap" />
                    <ui:TextBlock
                        FontTypography="Caption"
                        Foreground="{DynamicResource TextFillColorSecondaryBrush}"
                        Text="{ext:Loc Settings.Advanced.Description}"
                        TextWrapping="Wrap" />
                </StackPanel>
            </ui:CardExpander.Header>
            <StackPanel>
                <Grid Margin="0,0,0,8" ColumnDefinitions="*,Auto">
                    <ui:TextBlock Grid.Column="0" VerticalAlignment="Center" FontTypography="Body" Text="{ext:Loc Settings.Advanced.Option1}" />
                    <ui:ToggleSwitch Grid.Column="1" Margin="0" Cursor="Hand" IsChecked="{Binding ViewModel.IsOption1Enabled, Mode=TwoWay}" />
                </Grid>
                <Rectangle Height="1" Margin="0,0,0,8" Fill="{DynamicResource DividerStrokeColorDefaultBrush}" />
                <Grid ColumnDefinitions="*,Auto">
                    <ui:TextBlock Grid.Column="0" VerticalAlignment="Center" FontTypography="Body" Text="{ext:Loc Settings.Advanced.Option2}" />
                    <ui:ToggleSwitch Grid.Column="1" Margin="0" Cursor="Hand" IsChecked="{Binding ViewModel.IsOption2Enabled, Mode=TwoWay}" />
                </Grid>
            </StackPanel>
        </ui:CardExpander>
    </StackPanel>
</Grid>
```
