export type PanelView = 'Box' | 'Menu' | 'Manage' | 'Icons' | 'Appearance';
export type ThemeChoice = 'system' | 'light' | 'dark';
export type LanguageChoice = 'system' | 'zh-Hans' | 'en';
export type BoxIconSize = 12 | 16 | 20 | 24;

export interface BoxTileDto {
  key: string;
  itemKey: string;
  label: string;
  iconVersion: number;
}

export interface BoxGroupDto {
  id: string;
  name: string;
  rawName: string;
  isDefault: boolean;
  index: number;
  canMoveUp: boolean;
  canMoveDown: boolean;
  tiles: BoxTileDto[];
}

export interface IconSettingRowDto {
  key: string;
  label: string;
  boxed: boolean;
  iconVersion: number;
}

export interface OfflineSelectionDto {
  key: string;
  label: string;
  path: string;
}

export interface UnavailableIconDto {
  id: string;
  label: string;
  detail: string;
  source: string;
}

export interface AppearanceDto {
  theme: ThemeChoice;
  resolvedDark: boolean;
  language: LanguageChoice;
  languageTag: string;
  boxIconSize: BoxIconSize;
  showBoxIconNames: boolean;
  acrylic: boolean;
  opacity: number;
  startupEnabled: boolean;
  highContrast: boolean;
  animationsEnabled: boolean;
}

export interface TextsDto {
  trayIcons: string;
  done: string;
  organize: string;
  doneOrganizing: string;
  organizeIcons: string;
  organizeHint: string;
  settings: string;
  back: string;
  undo: string;
  newGroupButton: string;
  emptyBox: string;
  emptyBoxHint: string;
  oneIcon: string;
  iconCountTemplate: string;
  groupActionsTemplate: string;
  groupMenuHint: string;
  moveGroupUp: string;
  moveGroupDown: string;
  rename: string;
  dissolveGroup: string;
  groupDropHint: string;
  moveEarlier: string;
  moveLater: string;
  moveToGroup: string;
  groupNameExample: string;
  groupName: string;
  newGroup: string;
  renameGroup: string;
  save: string;
  cancel: string;
  appearanceAndStartup: string;
  appearanceLinkHint: string;
  trayIconsLinkHint: string;
  trayIconsHint: string;
  language: string;
  systemDefault: string;
  light: string;
  dark: string;
  appearance: string;
  appearanceHint: string;
  theme: string;
  iconSize: string;
  iconSizeHint: string;
  defaultSizeTemplate: string;
  showNames: string;
  systemAcrylic: string;
  acrylicHint: string;
  tint: string;
  tintHint: string;
  startup: string;
  startAtSignIn: string;
  startAtSignInHint: string;
  searchIcons: string;
  refresh: string;
  collected: string;
  rememberedOffline: string;
  forgetAutoCollect: string;
  available: string;
  unavailable: string;
  inspecting: string;
  inspectFailed: string;
  noMatchingIcons: string;
  explainIconTemplate: string;
  trayTools: string;
  openTrayBox: string;
  refreshTrayIcons: string;
  exitAndRestore: string;
  dropInGroupTemplate: string;
  releaseToCollect: string;
  releaseToRestore: string;
  releaseToCancel: string;
  releaseToKeep: string;
  releaseToMoveGroup: string;
  minimize: string;
  close: string;
}

export interface IconsViewDto {
  collected: IconSettingRowDto[];
  offline: OfflineSelectionDto[];
  available: IconSettingRowDto[];
  unavailable: UnavailableIconDto[];
  inspecting: boolean;
  inspectFailed: boolean;
}

export interface MainStateSnapshot {
  type: 'state';
  rev: number;
  view: PanelView;
  organizing: boolean;
  isPublicBuild: boolean;
  totalBoxedCount: number;
  groups: BoxGroupDto[];
  status: string;
  canUndo: boolean;
  appearance: AppearanceDto;
  texts: TextsDto;
  iconsView?: IconsViewDto;
  iconUpdates?: Record<string, { v: number; url: string }>;
  groupEditorError?: { requestId: number; message: string } | null;
  groupEditorClosed?: number;
}

export interface ExternalDragFrameMsg {
  type: 'dragFrame';
  active: boolean;
  mode: 'collect' | 'reorder';
  clientX: number;
  clientY: number;
  inside: boolean;
  organizing: boolean;
}

export interface QuickMenuStateMsg {
  type: 'quickMenuState';
  rev: number;
  openSeq: number;
  dark: boolean;
  acrylic: boolean;
  opacity: number;
  highContrast: boolean;
  animationsEnabled: boolean;
  languageTag: string;
  texts: {
    openTrayBox: string;
    settings: string;
    refreshTrayIcons: string;
    exitAndRestore: string;
  };
}

export interface TestQueryMsg {
  type: 'testQuery';
  id: string;
  query: string;
  arg?: string;
}

export type HostToUiMessage =
  | MainStateSnapshot
  | ExternalDragFrameMsg
  | QuickMenuStateMsg
  | TestQueryMsg;

export type UiToHostMessage =
  | { type: 'ready'; mode: 'main' | 'quick-menu' }
  | { type: 'navigate'; view: PanelView }
  | { type: 'navigateBack' }
  | { type: 'toggleOrganize' }
  | { type: 'undo' }
  | { type: 'tilePointerDown'; itemKey: string; right: boolean; clientX: number; clientY: number }
  | { type: 'tilePointerUp'; clientX: number; clientY: number }
  | { type: 'tileKeyActivate'; itemKey: string; centerX: number; centerY: number }
  | { type: 'tileMove'; itemKey: string; groupId: string; beforeKey: string | null }
  | { type: 'groupCreate'; requestId: number; name: string }
  | { type: 'groupRename'; requestId: number; groupId: string; name: string }
  | { type: 'groupMove'; groupId: string; destination: number }
  | { type: 'groupDissolve'; groupId: string }
  | { type: 'groupDragState'; active: boolean; statusText?: string }
  | { type: 'dragSlotReport'; groupId: string | null; beforeKey: string | null; acceptsBlank: boolean; feedback: string }
  | { type: 'setTheme'; theme: ThemeChoice }
  | { type: 'setLanguage'; language: LanguageChoice }
  | { type: 'setBoxIconSize'; size: BoxIconSize }
  | { type: 'setShowBoxIconNames'; value: boolean }
  | { type: 'setAcrylic'; value: boolean }
  | { type: 'setOpacity'; value: number }
  | { type: 'setStartup'; value: boolean }
  | { type: 'setIconBoxed'; itemKey: string; boxed: boolean }
  | { type: 'forgetOffline'; key: string }
  | { type: 'refreshIcons' }
  | { type: 'escapePressed' }
  | { type: 'windowDragStart'; seq: number }
  | { type: 'windowDragEnd'; seq: number }
  | { type: 'windowMinimize' }
  | { type: 'windowClose' }
  | { type: 'quickMenuAction'; action: 'open' | 'settings' | 'refresh' | 'exit' }
  | { type: 'quickMenuClose' }
  | { type: 'quickMenuMeasure'; width: number; height: number }
  | { type: 'testMenuAction'; action: 'open' | 'refresh' | 'settings' | 'exit' }
  | { type: 'testQueryResult'; id: string; value: string };

export function formatTemplate(template: string, arg: string | number): string {
  return template.replace('{0}', String(arg));
}
