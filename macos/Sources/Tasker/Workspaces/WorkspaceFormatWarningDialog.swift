import AppKit
import SwiftUI

struct WorkspaceFormatWarningDialog: View {
    let warning: WorkspaceFormatWarning
    let dismiss: () -> Void
    @Environment(\.localizer) private var l
    @Environment(\.colorScheme) private var colorScheme

    var body: some View {
        ZStack {
            DesignColor.ovl.color
                .ignoresSafeArea()
            VStack(alignment: .leading, spacing: 0) {
                Text(title)
                    .font(.design(DesignTypography.titleSize, weight: DesignTypography.semiboldWeight))
                    .padding(.bottom, DesignSpacing.gap8)
                Text(warningBody)
                    .font(.design(DesignTypography.baseSize))
                    .foregroundStyle(DesignColor.mut.color)
                    .fixedSize(horizontal: false, vertical: true)
                    .textSelection(.enabled)
                if case .old = warning {
                    Text(l.string(.workspaceFormatMigrateCommand))
                        .font(.design(DesignTypography.monoSize, mono: true))
                        .foregroundStyle(DesignColor.tx.color)
                        .padding(.horizontal, DesignSpacing.gap10)
                        .padding(.vertical, DesignSpacing.gap8)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .background(DesignColor.hov.color, in: RoundedRectangle(cornerRadius: DesignRadius.control))
                        .padding(.top, 14)
                }
                HStack(spacing: DesignSpacing.gap8) {
                    Spacer(minLength: 0)
                    if case .old = warning {
                        Button(l.string(.workspaceFormatCopyMigrate)) {
                            let board = NSPasteboard.general
                            board.clearContents()
                            board.setString("tasker migrate", forType: .string)
                        }
                    }
                    Button(l.string(.workspaceFormatDismiss), action: dismiss)
                        .buttonStyle(.borderedProminent)
                        .keyboardShortcut(.defaultAction)
                }
                .padding(.top, 20)
            }
            .padding(24)
            .frame(width: 440)
            .background(DesignColor.panel.color, in: RoundedRectangle(cornerRadius: DesignRadius.dialog))
            .overlay {
                RoundedRectangle(cornerRadius: DesignRadius.dialog)
                    .stroke(DesignColor.line.color, lineWidth: DesignLayout.borderWidth)
            }
            .designShadow(DesignShadow.popup, scheme: colorScheme)
        }
        .accessibilityAddTraits(.isModal)
    }

    private var title: String {
        switch warning {
        case .old: l.string(.workspaceFormatOldTitle)
        case .newer: l.string(.workspaceFormatNewerTitle)
        }
    }

    private var warningBody: String {
        switch warning {
        case let .old(count): l.string(.workspaceFormatOldBody, count)
        case let .newer(count): l.string(.workspaceFormatNewerBody, count)
        }
    }
}
