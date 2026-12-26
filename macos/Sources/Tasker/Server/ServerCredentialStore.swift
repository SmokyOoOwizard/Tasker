import Foundation
import Security

/// Stores the server tokens keyed by the normalised server address.
protocol ServerCredentialStore: Sendable {
    func data(for server: String) -> Data?
    @discardableResult func save(_ data: Data, for server: String) -> Bool
    func remove(for server: String)
}

/// Refresh and access tokens in the login Keychain. The server address is the
/// item account, so credentials never follow a changed URL by accident.
struct KeychainServerCredentialStore: ServerCredentialStore {
    let service: String

    init(service: String = "com.technotronika.tasker.server-credentials") {
        self.service = service
    }

    func data(for server: String) -> Data? {
        let query: [String: Any] = [
            kSecClass as String: kSecClassGenericPassword,
            kSecAttrService as String: service,
            kSecAttrAccount as String: server,
            kSecMatchLimit as String: kSecMatchLimitOne,
            kSecReturnData as String: true,
        ]
        var result: CFTypeRef?
        guard SecItemCopyMatching(query as CFDictionary, &result) == errSecSuccess else { return nil }
        return result as? Data
    }

    @discardableResult
    func save(_ data: Data, for server: String) -> Bool {
        let query: [String: Any] = [
            kSecClass as String: kSecClassGenericPassword,
            kSecAttrService as String: service,
            kSecAttrAccount as String: server,
        ]
        let status = SecItemUpdate(query as CFDictionary, [kSecValueData as String: data] as CFDictionary)
        if status == errSecItemNotFound {
            var item = query
            item[kSecValueData as String] = data
            item[kSecAttrLabel as String] = "Tasker server credentials"
            return SecItemAdd(item as CFDictionary, nil) == errSecSuccess
        }
        return status == errSecSuccess
    }

    func remove(for server: String) {
        let query: [String: Any] = [
            kSecClass as String: kSecClassGenericPassword,
            kSecAttrService as String: service,
            kSecAttrAccount as String: server,
        ]
        SecItemDelete(query as CFDictionary)
    }
}
