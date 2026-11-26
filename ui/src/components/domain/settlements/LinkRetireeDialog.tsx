import { useQuery,useQueryClient } from "@tanstack/react-query";
import { Link as LinkIcon, Loader2,Search } from "lucide-react";
import { useEffect,useState } from "react";

import { retireeApi } from "@/api/retirees";
import type { RetireeListItem } from "@/api/retirees";
import type { SettlementItemDto } from "@/api/settlements";
import { settlementApi } from "@/api/settlements";
import { Badge,BaseFormDialog, Button, Input, Text } from "@/components/ui";
import { useApiMutation } from "@/hooks";
import { getSettlementExecutionState } from "@/lib/settlementExecutionState";
import { cn, normalizeArabicDigits } from "@/lib/utils";

interface LinkRetireeDialogProps {
    open: boolean;
    onOpenChange: (open: boolean) => void;
    item: SettlementItemDto | null;
    onLinked: () => void;
}

export function LinkRetireeDialog({ open, onOpenChange, item, onLinked }: LinkRetireeDialogProps) {
    const queryClient = useQueryClient();
    const [searchTerm, setSearchTerm] = useState("");
    const [debouncedSearch, setDebouncedSearch] = useState("");
    const [selectedRetireeId, setSelectedRetireeId] = useState<number | null>(null);
    const sameMilitaryNumber = (number?: string | null) => !!item?.militaryNumber?.trim()
        && normalizeArabicDigits(item.militaryNumber).trim() === normalizeArabicDigits(number ?? "").trim();

    useEffect(() => {
        const timer = setTimeout(() => {
            setDebouncedSearch(searchTerm);
        }, 500);
        return () => clearTimeout(timer);
    }, [searchTerm]);

    // Reset state when opening a new item
    useEffect(() => {
        if (open) {
            const timer = setTimeout(() => {
                setSearchTerm("");
                setDebouncedSearch("");
                setSelectedRetireeId(item?.retireeID ?? null);
            }, 0);
            return () => clearTimeout(timer);
        }
    }, [open, item]);

    const { data: searchResults, isLoading: isSearching } = useQuery({
        queryKey: ["retirees-search", debouncedSearch],
        queryFn: () => retireeApi.getAll({ page: 1, pageSize: 15, search: debouncedSearch, isProcessed: true }),
        enabled: open && debouncedSearch.length > 1,
    });

    const linkMutation = useApiMutation(
        async () => {
            if (!item || !selectedRetireeId) return;
            
            await settlementApi.executeItem({
                settlementItemID: item.settlementItemID,
                retireeID: selectedRetireeId
            });
        },
        {
            successMessage: "تم تنفيذ التسوية بنجاح",
            onSuccessCallback: () => {
                if (selectedRetireeId) {
                    queryClient.invalidateQueries({ queryKey: ["financial-entitlements", selectedRetireeId] });
                    queryClient.invalidateQueries({ queryKey: ["active-entitlement", selectedRetireeId] });
                    queryClient.invalidateQueries({ queryKey: ["retiree-statement", String(selectedRetireeId)] });
                    queryClient.invalidateQueries({ queryKey: ["settlements", selectedRetireeId] });
                    queryClient.invalidateQueries({ queryKey: ["retiree", selectedRetireeId] });
                    queryClient.invalidateQueries({ queryKey: ["retirement-file"] });
                    queryClient.invalidateQueries({ queryKey: ["financial-entitlements-search"] });
                }
                onLinked();
                onOpenChange(false);
            }
        }
    );

    const handleLink = () => {
        if (!selectedRetireeId || !searchResults?.items.some(r => r.retireeID === selectedRetireeId && sameMilitaryNumber(r.militaryNumber))) return;
        linkMutation.mutate({}); // Passing empty object to satisfy type requirement
    };

    return (
        <BaseFormDialog
            open={open}
            onOpenChange={onOpenChange}
            title="تنفيذ تسوية المتقاعد"
            size="md"
            footer={
                <div className="flex justify-end gap-2 w-full">
                    <Button variant="outline" onClick={() => onOpenChange(false)}>إلغاء</Button>
                    <Button
                        className="gap-2"
                        onClick={handleLink}
                        loading={linkMutation.isPending}
                        disabled={!selectedRetireeId || !searchResults?.items.some(r => r.retireeID === selectedRetireeId && sameMilitaryNumber(r.militaryNumber))}
                    >
                        <LinkIcon className="w-4 h-4" />
                        تنفيذ التسوية
                    </Button>
                </div>
            }
        >
            <div className="space-y-6" dir="rtl">
                {/* Item Info */}
                {item && (
                    <div className="bg-muted/30 p-4 rounded-xl border border-primary">
                        <h4 className="text-sm font-bold text-muted-foreground mb-3 border-b pb-2">بيانات القيد في القرار</h4>
                        <div className="grid grid-cols-1 sm:grid-cols-2 gap-4 text-sm">
                            <div>
                                <Text variant="caption" className="mb-1">الاسم كما ورد في القرار</Text>
                                <p className="font-bold">{item.retireeFullName}</p>
                            </div>
                            <div>
                                <Text variant="caption" className="mb-1">الرقم العسكري</Text>
                                <p className="font-mono">{item.militaryNumber || "غير متوفر"}</p>
                            </div>
                        </div>
                        {item && getSettlementExecutionState(item) === "pending" && <p className="mt-3 text-xs text-muted-foreground">المتقاعد المرتبط حاليًا: {item.retireeID}. لم تنفذ التسوية بعد.</p>}
                    </div>
                )}

                {/* Search */}
                <div className="space-y-3">
                    <h4 className="text-sm font-bold">البحث عن المتقاعد في النظام</h4>
                    <div className="relative">
                        <Search className="absolute end-3 top-1/2 -translate-y-1/2 w-4 h-4 text-muted-foreground" />
                        <Input
                            placeholder="ابحث بالاسم أو الرقم العسكري أو الوطني..."
                            className="pe-9"
                            value={searchTerm}
                            onChange={(e) => setSearchTerm(e.target.value)}
                            autoComplete="off"
                        />
                    </div>
                </div>

                {/* Results Area */}
                <div className="max-h-64 h-auto overflow-y-auto border rounded-xl divide-y bg-card flex flex-col items-center">
                    {!debouncedSearch || debouncedSearch.length < 2 ? (
                        <div className="text-sm text-muted-foreground m-auto p-4 text-center">
                            الرجاء إدخال حرفين على الأقل للبحث عن المتقاعدين.
                        </div>
                    ) : isSearching ? (
                        <div className="flex items-center gap-2 m-auto p-4 text-muted-foreground">
                            <Loader2 className="w-4 h-4 animate-spin" /> جاري البحث...
                        </div>
                    ) : searchResults?.items?.length === 0 ? (
                        <div className="text-sm text-muted-foreground m-auto p-4 text-center">
                            لا يوجد نتائج متطابقة للبحث.
                        </div>
                    ) : (
                        <div className="w-full flex flex-col">
                            {searchResults?.items.map((retiree: RetireeListItem) => (
                                <div
                                    key={retiree.retireeID}
                                    onClick={() => { if (sameMilitaryNumber(retiree.militaryNumber)) setSelectedRetireeId(retiree.retireeID); }}
                                    onKeyDown={(e: React.KeyboardEvent) => { if ((e.key === 'Enter' || e.key === ' ') && sameMilitaryNumber(retiree.militaryNumber)) { e.preventDefault(); setSelectedRetireeId(retiree.retireeID); } }}
                                    role="button"
                                    aria-disabled={!sameMilitaryNumber(retiree.militaryNumber)}
                                    tabIndex={sameMilitaryNumber(retiree.militaryNumber) ? 0 : -1}
                                    className={cn(
                                        "p-3 flex items-start gap-3 cursor-pointer transition-colors focus-visible:ring-2 focus-visible:ring-primary focus-visible:ring-inset hover:bg-muted/40",
                                        !sameMilitaryNumber(retiree.militaryNumber) && "opacity-50 cursor-not-allowed",
                                        selectedRetireeId === retiree.retireeID ? "bg-primary/5 border-e-[3px] border-e-primary" : ""
                                    )}
                                >
                                    <div className="w-10 h-10 rounded-full bg-secondary text-secondary-foreground flex items-center justify-center font-bold shrink-0">
                                        {retiree.fullName.charAt(0)}
                                    </div>
                                    <div className="flex-1 space-y-1 text-sm text-start">
                                        <p className="font-bold">{retiree.fullName}</p>
                                        {!sameMilitaryNumber(retiree.militaryNumber) && <Text variant="caption">الرقم العسكري مختلف؛ لا يمكن اختياره.</Text>}
                                        <div className="flex flex-wrap gap-2">
                                            {retiree.militaryNumber && (
                                                <span className="text-muted-foreground text-xs">الرقم العسكري: <span className="font-mono" dir="ltr">{retiree.militaryNumber}</span></span>
                                            )}
                                        </div>
                                    </div>
                                    <div className="shrink-0 text-start">
                                        <Badge variant="outline">{retiree.rankName || "بدون رتبة"}</Badge>
                                    </div>
                                </div>
                            ))}
                        </div>
                    )}
                </div>
            </div>
        </BaseFormDialog>
    );
}
