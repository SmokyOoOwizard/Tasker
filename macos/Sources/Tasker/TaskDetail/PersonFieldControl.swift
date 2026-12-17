import SwiftUI

struct PersonAvatarView: View {
    let name: String
    var size: CGFloat = 22
    var empty = false

    private var initial: String {
        let text = name.trimmingCharacters(in: .whitespacesAndNewlines)
        return text.isEmpty ? "" : String(text.prefix(1)).uppercased()
    }

    var body: some View {
        ZStack {
            Circle().fill(empty ? DesignColor.panel.color : DesignColor.accbg.color)
            if empty {
                Text(verbatim: "–").font(.design(size * 0.5)).foregroundStyle(DesignColor.dim.color)
            } else if initial.isEmpty {
                Image(systemName: "person").font(.system(size: size * 0.45)).foregroundStyle(DesignColor.acc.color)
            } else {
                Text(verbatim: initial)
                    .font(.design(size * 0.41, weight: DesignTypography.semiboldWeight))
                    .foregroundStyle(DesignColor.acc.color)
            }
        }
        .frame(width: size, height: size)
        .overlay(Circle().strokeBorder(empty ? DesignColor.line2.color : .clear, lineWidth: DesignLayout.borderWidth))
    }
}

/// The selected variant 03: a search combobox directly in the property row.
struct PersonFieldControl: View {
    let field: TaskFieldValue
    let vocabulary: TaskListVocabulary
    var highlight = false
    let set: ([String]) -> Void
    @Environment(\.localizer) private var l
    @State private var open = false
    @State private var query = ""
    @State private var hover = false
    @FocusState private var searchFocused: Bool

    private var filtered: [TaskListVocabulary.Person] {
        let text = query.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !text.isEmpty else { return vocabulary.people }
        return vocabulary.people.filter { $0.username.localizedCaseInsensitiveContains(text) }
    }

    private var border: Color {
        if highlight { return DesignColor.red.color }
        if open || searchFocused { return DesignColor.acc.color }
        return hover ? DesignColor.dim.color : DesignColor.line2.color
    }

    private var background: Color {
        open || searchFocused ? DesignColor.panel.color : (hover ? DesignColor.hov.color : DesignColor.panel.color)
    }

    private func selected(_ person: TaskListVocabulary.Person) -> Bool {
        field.values.contains { $0.caseInsensitiveCompare(person.id.uuidString) == .orderedSame }
    }

    private func name(for id: String, index: Int) -> String {
        if let person = vocabulary.person(id: id) { return person.username }
        return field.texts.indices.contains(index) ? field.texts[index] : String(id.prefix(8))
    }

    private func person(for id: String) -> TaskListVocabulary.Person? {
        vocabulary.person(id: id)
    }

    private func meta(_ person: TaskListVocabulary.Person) -> String {
        var parts: [String] = []
        if vocabulary.isCurrent(person) { parts.append(l.string(.webPersonYou)) }
        if person.isAgent { parts.append(l.string(.webPersonAgent)) }
        return parts.joined(separator: " · ")
    }

    private func select(_ person: TaskListVocabulary.Person) {
        let id = person.id.uuidString.lowercased()
        if field.multiple {
            let next: [String]
            if selected(person) {
                next = field.values.filter { $0.caseInsensitiveCompare(id) != .orderedSame }
            } else {
                next = field.values + [id]
            }
            set(next)
            query = ""
            searchFocused = true
        } else {
            set([id])
            query = ""
            open = false
        }
    }

    private func clear() {
        set([])
        query = ""
        open = false
    }

    var body: some View {
        control
            .onHover { hover = $0 }
            .popover(isPresented: $open, arrowEdge: .bottom) { chooser }
            .onChange(of: open) { if !open { query = "" } }
    }

    @ViewBuilder
    private var control: some View {
        if field.multiple {
            multipleControl
        } else if let id = field.values.first {
            selectedControl(id: id)
        } else {
            emptyControl
        }
    }

    private var multipleControl: some View {
        BoardFlowLayout(spacing: 4) {
            ForEach(Array(field.values.enumerated()), id: \.offset) { index, id in
                token(id: id, text: name(for: id, index: index))
            }
            TextField(l.string(field.values.isEmpty ? .webPersonSearchPlaceholder : .webPersonAddMore), text: $query)
                .textFieldStyle(.plain)
                .focused($searchFocused)
                .font(.design(DesignTypography.baseSize))
                .frame(width: 92)
                .onChange(of: searchFocused) { if searchFocused { open = true } }
                .onChange(of: query) { if !open && searchFocused { open = true } }
        }
        .padding(.leading, 5)
        .padding(.trailing, 5)
        .padding(.vertical, 3)
        .frame(maxWidth: .infinity, minHeight: 28, alignment: .leading)
        .background(background, in: RoundedRectangle(cornerRadius: DesignRadius.control))
        .overlay(RoundedRectangle(cornerRadius: DesignRadius.control).strokeBorder(border, lineWidth: DesignLayout.borderWidth))
        .contentShape(Rectangle())
        .onTapGesture { searchFocused = true; if !open { open = true } }
    }

    private func token(id: String, text: String) -> some View {
        let person = person(for: id)
        return HStack(spacing: 4) {
            PersonAvatarView(name: text, size: 20)
            Text(verbatim: text).lineLimit(1).font(.design(DesignTypography.smallSize))
            Button {
                set(field.values.filter { $0.caseInsensitiveCompare(id) != .orderedSame })
            } label: {
                MockupIconView(icon: .x, size: 9).foregroundStyle(DesignColor.dim.color)
                    .frame(width: 16, height: 16)
                    .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .help(l.string(.webPersonClear))
        }
        .padding(.leading, 2)
        .padding(.trailing, 3)
        .frame(height: 22)
        .background(DesignColor.accbg.color, in: Capsule())
        .overlay(Capsule().strokeBorder(DesignColor.line2.color, lineWidth: DesignLayout.borderWidth))
        .help(person.flatMap { meta($0).isEmpty ? nil : meta($0) } ?? "")
    }

    private func selectedControl(id: String) -> some View {
        let title = name(for: id, index: 0)
        let person = person(for: id)
        return HStack(spacing: 5) {
            Button {
                open = true
            } label: {
                HStack(spacing: 6) {
                    PersonAvatarView(name: title, size: 22)
                    Text(verbatim: title).lineLimit(1).font(.design(DesignTypography.baseSize))
                    if let person, !meta(person).isEmpty {
                        Text(verbatim: meta(person))
                            .font(.design(DesignTypography.captionSize))
                            .foregroundStyle(DesignColor.dim.color)
                            .lineLimit(1)
                    }
                    Spacer(minLength: 0)
                }
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)

            Button { clear() } label: {
                MockupIconView(icon: .x, size: 10)
                    .foregroundStyle(DesignColor.dim.color)
                    .frame(width: 18, height: 18)
                    .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .help(l.string(.webPersonClear))

            MockupIconView(icon: .chevronDown, size: 10)
                .foregroundStyle(DesignColor.dim.color)
        }
        .padding(.leading, 5)
        .padding(.trailing, 5)
        .frame(maxWidth: .infinity, minHeight: 28)
        .background(background, in: RoundedRectangle(cornerRadius: DesignRadius.control))
        .overlay(RoundedRectangle(cornerRadius: DesignRadius.control).strokeBorder(border, lineWidth: DesignLayout.borderWidth))
    }

    private var emptyControl: some View {
        Button {
            open = true
        } label: {
            HStack(spacing: 6) {
                MockupIconView(icon: .search, size: 12).foregroundStyle(DesignColor.dim.color)
                Text(l.string(.webPersonSearchPlaceholder))
                    .font(.design(DesignTypography.baseSize))
                    .foregroundStyle(DesignColor.dim.color)
                Spacer(minLength: 0)
                MockupIconView(icon: .chevronDown, size: 10).foregroundStyle(DesignColor.dim.color)
            }
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .padding(.leading, 5)
        .padding(.trailing, 5)
        .frame(maxWidth: .infinity, minHeight: 28)
        .background(background, in: RoundedRectangle(cornerRadius: DesignRadius.control))
        .overlay(RoundedRectangle(cornerRadius: DesignRadius.control).strokeBorder(border, lineWidth: DesignLayout.borderWidth))
    }

    @ViewBuilder
    private var chooser: some View {
        VStack(alignment: .leading, spacing: 0) {
            Text(verbatim: field.name)
                .font(.design(DesignTypography.baseSize, weight: DesignTypography.semiboldWeight))
                .padding(.horizontal, DesignSpacing.toastPadX)
                .padding(.top, DesignSpacing.gap10)
            if !field.multiple {
                TextField(l.string(.webPersonSearchPlaceholder), text: $query)
                    .textFieldStyle(.roundedBorder)
                    .focused($searchFocused)
                    .padding(.horizontal, DesignSpacing.toastPadX)
                    .padding(.vertical, DesignSpacing.gap10)
                    .task {
                        try? await Task.sleep(for: .milliseconds(120))
                        searchFocused = true
                    }
            } else {
                Color.clear.frame(height: DesignSpacing.gap10)
            }
            DesignDivider()
            ScrollView {
                LazyVStack(alignment: .leading, spacing: 0) {
                    if !field.required {
                        Button { clear() } label: {
                            HStack(spacing: DesignSpacing.gap8) {
                                PersonAvatarView(name: "", size: 22, empty: true)
                                Text(l.string(.webPersonNoAssignee))
                                Spacer(minLength: 0)
                            }
                            .padding(.horizontal, DesignSpacing.gap10)
                            .frame(height: 28)
                            .contentShape(Rectangle())
                        }
                        .buttonStyle(.plain)
                    }
                    Text(l.string(.webPersonLocalUsers).uppercased(with: l.locale))
                        .font(.design(DesignTypography.captionSize))
                        .tracking(0.4)
                        .foregroundStyle(DesignColor.dim.color)
                        .padding(.horizontal, DesignSpacing.gap10)
                        .padding(.top, DesignSpacing.gap8)
                        .padding(.bottom, 2)
                    ForEach(filtered) { person in
                        Button { select(person) } label: {
                            HStack(spacing: DesignSpacing.gap8) {
                                PersonAvatarView(name: person.username, size: 22)
                                Text(verbatim: person.username).lineLimit(1)
                                if !meta(person).isEmpty {
                                    Text(verbatim: meta(person))
                                        .font(.design(DesignTypography.captionSize))
                                        .foregroundStyle(DesignColor.dim.color)
                                        .lineLimit(1)
                                }
                                Spacer(minLength: 0)
                                if selected(person) {
                                    Image(systemName: "checkmark")
                                        .font(.system(size: 11, weight: .semibold))
                                        .foregroundStyle(DesignColor.acc.color)
                                }
                            }
                            .padding(.horizontal, DesignSpacing.gap10)
                            .frame(height: 28)
                            .contentShape(Rectangle())
                        }
                        .buttonStyle(.plain)
                    }
                    if filtered.isEmpty {
                        Text(l.string(.webPersonNotFound))
                            .foregroundStyle(DesignColor.dim.color)
                            .padding(DesignSpacing.gap10)
                    }
                }
                .padding(DesignSpacing.gap6)
            }
            .frame(height: 236)
        }
        .font(.design(DesignTypography.baseSize))
        .frame(width: 340)
    }
}
